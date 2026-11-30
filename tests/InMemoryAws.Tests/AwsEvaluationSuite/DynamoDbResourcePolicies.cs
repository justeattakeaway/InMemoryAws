using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the resource-based policy family (<c>ddb-rbp-*</c>) inlines in every Python file: the
/// one-statement policy (<c>_doc</c>), its comparison by meaning (<c>_canon</c>), the on-demand table
/// (<c>_make_table</c>, <c>_delete_table</c>), the put that waits for GetResourcePolicy to serve its
/// revision (<c>_put_policy</c>, <c>_await_revision</c>), <c>_await_no_policy</c>,
/// <c>_get_policy_or_code</c>, and the refusal that retries past <c>ResourceInUseException</c>
/// (<c>_error</c>, <c>_error_code</c>, <c>_error_code_and_message</c>).
/// </summary>
/// <remarks>
/// Real AWS applies a policy put asynchronously (GET lags it, a further update is briefly
/// <c>ResourceInUseException</c>); the library applies it at once, so the waits pass on their first
/// probe. They are kept so a port reads as its check.
/// </remarks>
public static class ResourcePolicyChecks
{
    /// <summary><c>_SETTLE_DEADLINE_S</c>: every wait polls its condition within this bound.</summary>
    public const double SettleDeadlineSeconds = 180;

    /// <summary>
    /// <c>_doc(ctx, arn, actions, principal=..., effect=..., version=..., sid=...)</c>: a one-statement
    /// policy, one principal (the account's root unless given), the actions, the resource.
    /// A <paramref name="version"/> of <see langword="null"/> leaves <c>Version</c> out.
    /// </summary>
    public static JsonObject Doc(
        FidelityContext ctx,
        string arn,
        IEnumerable<string> actions,
        string? principal = null,
        string effect = "Allow",
        string? version = "2012-10-17",
        string? sid = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(arn);
        var partition = arn.Split(':')[1];
        var statement = new JsonObject();
        if (sid is not null)
        {
            statement["Sid"] = sid;
        }

        statement["Effect"] = effect;
        statement["Principal"] = new JsonObject { ["AWS"] = principal ?? $"arn:{partition}:iam::{ctx.Account}:root" };
        statement["Action"] = new JsonArray([.. actions.Select(a => (JsonNode?)JsonValue.Create(a))]);
        statement["Resource"] = arn;
        var doc = new JsonObject();
        if (version is not null)
        {
            doc["Version"] = version;
        }

        doc["Statement"] = new JsonArray(statement);
        return doc;
    }

    /// <summary>
    /// Python's <c>json.dumps(value)</c> (<c>", "</c> and <c>": "</c> between members), or with
    /// <c>separators=(",", ":")</c> when <paramref name="compact"/>.
    /// </summary>
    public static string Dumps(JsonNode? value, bool compact = false)
    {
        var builder = new StringBuilder();
        WriteJson(builder, value, compact ? "," : ", ", compact ? ":" : ": ");
        return builder.ToString();
    }

    /// <summary><c>json.loads(text)</c>.</summary>
    public static JsonNode Loads(string text) => JsonNode.Parse(text) ?? throw Fail($"not a JSON document: {Py.Repr(text)}");

    /// <summary>
    /// <c>_canon(doc) == _canon(other)</c>: the two policies mean the same, with every list-or-scalar
    /// field (<c>Action</c>, <c>NotAction</c>, <c>Resource</c>, <c>NotResource</c>, each principal) as
    /// a sorted list and the statements in a fixed order. AWS stores the document re-serialised, so
    /// the comparison is over meaning, never over bytes.
    /// </summary>
    public static bool SameMeaning(JsonNode doc, JsonNode other) =>
        Py.Equal(Repr(Canon(doc)), Repr(Canon(other)));

    /// <summary>The value as Python's <c>repr()</c> shows a parsed JSON document.</summary>
    public static JsonElement Repr(JsonNode? node) => JsonSerializer.SerializeToElement(node);

    private static JsonObject Canon(JsonNode doc)
    {
        var source = doc.AsObject();
        var output = new JsonObject();
        foreach (var (key, value) in source)
        {
            if (key != "Statement")
            {
                output[key] = value?.DeepClone();
            }
        }

        var statements = source["Statement"] is JsonArray list ? [.. list] : new List<JsonNode?> { source["Statement"] };
        var canon = new List<JsonObject>();
        foreach (var statement in statements)
        {
            var copy = statement!.DeepClone().AsObject();
            foreach (var key in new[] { "Action", "NotAction", "Resource", "NotResource" })
            {
                if (copy[key] is { } member)
                {
                    copy[key] = AsSortedList(member);
                }
            }

            if (copy["Principal"] is JsonObject principal)
            {
                var sorted = new JsonObject();
                foreach (var (key, value) in principal)
                {
                    sorted[key] = AsSortedList(value!);
                }

                copy["Principal"] = sorted;
            }

            canon.Add(copy);
        }

        output["Statement"] = new JsonArray([.. canon.OrderBy(s => Py.Repr(SortedKeys(s)), StringComparer.Ordinal)]);
        return output;
    }

    private static JsonArray AsSortedList(JsonNode value) =>
        value is JsonArray list
            ? new JsonArray([.. list.Select(v => v!.DeepClone()).OrderBy(v => Dumps(v), StringComparer.Ordinal)])
            : new JsonArray(value.DeepClone());

    private static JsonNode? SortedKeys(JsonNode? node) => node switch
    {
        JsonObject obj => new JsonObject(obj.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, SortedKeys(p.Value)))),
        JsonArray array => new JsonArray([.. array.Select(SortedKeys)]),
        _ => node?.DeepClone(),
    };

    /// <summary>
    /// <c>_make_table(ctx, name, region=..., **extra)</c>: an on-demand table keyed on <c>id</c>, tagged
    /// with the check, its delete registered before anything else can fail, waited ACTIVE, and described.
    /// </summary>
    public static async Task<TableDescription> MakeTable(
        FidelityContext ctx, string check, string name, string? region = null, Action<CreateTableRequest>? extra = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var ddb = ctx.DynamoClient(region);
        var request = new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = check }],
        };
        extra?.Invoke(request);
        await ddb.CreateTableAsync(request);
        ctx.OnCleanup(() => DeleteTable(ddb, name));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 60);
        return (await ddb.DescribeTableAsync(name)).Table;
    }

    /// <summary><c>_delete_table</c>: DeleteTable, retried while a policy update is pending; a missing table is done.</summary>
    public static async Task DeleteTable(IAmazonDynamoDB ddb, string name)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(SettleDeadlineSeconds);
        while (true)
        {
            try
            {
                await ddb.DeleteTableAsync(name);
                return;
            }
            catch (ResourceNotFoundException)
            {
                return;
            }
            catch (ResourceInUseException) when (FidelityTime.UtcNow < deadline)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }
    }

    /// <summary><c>_retry_in_use(fn)</c>: fn(), retried while the table still has a policy update pending.</summary>
    public static async Task<T> RetryInUse<T>(Func<Task<T>> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(SettleDeadlineSeconds);
        while (true)
        {
            try
            {
                return await call();
            }
            catch (ResourceInUseException) when (FidelityTime.UtcNow < deadline)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// <c>_put_policy(ddb, arn, doc, **kwargs)</c>: PutResourcePolicy (retried while a previous update
    /// is pending), then polled until GET serves the returned revision. Returns that RevisionId.
    /// </summary>
    public static Task<string> PutPolicy(IAmazonDynamoDB ddb, string arn, JsonNode doc, Action<PutResourcePolicyRequest>? extra = null) =>
        PutPolicy(ddb, arn, Dumps(doc), extra);

    /// <inheritdoc cref="PutPolicy(IAmazonDynamoDB, string, JsonNode, Action{PutResourcePolicyRequest}?)"/>
    public static async Task<string> PutPolicy(IAmazonDynamoDB ddb, string arn, string policy, Action<PutResourcePolicyRequest>? extra = null)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var request = new PutResourcePolicyRequest { ResourceArn = arn, Policy = policy };
        extra?.Invoke(request);
        var rev = (await RetryInUse(() => ddb.PutResourcePolicyAsync(request))).RevisionId;
        await AwaitRevision(ddb, arn, rev);
        return rev;
    }

    /// <summary><c>_await_revision(ddb, arn, rev)</c>: GetResourcePolicy until it serves <paramref name="rev"/>.</summary>
    public static async Task<PolicyAnswer> AwaitRevision(IAmazonDynamoDB ddb, string arn, string rev)
    {
        var clock = FidelityTime.StartNew();
        PolicyAnswer? last = null;
        while (clock.Elapsed.TotalSeconds < SettleDeadlineSeconds)
        {
            last = await GetPolicyOrCode(ddb, arn);
            if (last.IsPolicy && last.RevisionId == rev)
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail(
            $"revision {Py.Repr(rev)} of the policy on {arn} was never served by GetResourcePolicy within " +
            $"{SettleDeadlineSeconds.ToString(CultureInfo.InvariantCulture)}s; last answer {last?.Repr()}");
    }

    /// <summary><c>_await_no_policy(ddb, arn)</c>: GetResourcePolicy until it stops serving a document; the refusal it then gives.</summary>
    public static async Task<PolicyAnswer> AwaitNoPolicy(IAmazonDynamoDB ddb, string arn)
    {
        var clock = FidelityTime.StartNew();
        PolicyAnswer? last = null;
        while (clock.Elapsed.TotalSeconds < SettleDeadlineSeconds)
        {
            last = await GetPolicyOrCode(ddb, arn);
            if (!last.IsPolicy)
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail(
            $"GetResourcePolicy on {arn} still served {last?.Repr()} {SettleDeadlineSeconds.ToString(CultureInfo.InvariantCulture)}s " +
            "after the policy was removed");
    }

    /// <summary><c>_get_policy_or_code(ddb, arn)</c>: GetResourcePolicy's <c>{Policy, RevisionId}</c>, or the refusal it raised.</summary>
    public static async Task<PolicyAnswer> GetPolicyOrCode(IAmazonDynamoDB ddb, string arn)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var (response, error) = await FidelityContext.Capture(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn }));
        return error is not null
            ? new PolicyAnswer(null, null, error.Code, error.Message)
            : new PolicyAnswer(response!.Policy, response.RevisionId, null, null);
    }

    /// <summary>
    /// <c>_error(fn)</c> / <c>_error_code(fn)</c> / <c>_error_code_and_message(fn)</c>: the (code, message)
    /// fn() raises, once no policy update is pending on the table (<c>ResourceInUseException</c> is
    /// retried, bounded). Raises when the call SUCCEEDS: real AWS rejects it.
    /// </summary>
    public static async Task<(string? Code, string? Message)> Refusal<T>(Func<Task<T>> call)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(call);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(SettleDeadlineSeconds);
        while (true)
        {
            var (response, error) = await FidelityContext.Capture(call);
            if (error is null)
            {
                throw Fail($"the call succeeded ({Py.Repr(Answer(response!))}); real AWS rejects it");
            }

            if (error.Code == "ResourceInUseException" && FidelityTime.UtcNow < deadline)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
                continue;
            }

            return (error.Code, error.Message);
        }
    }

    /// <summary>A <c>(code, message)</c> pair's Python repr.</summary>
    public static string ErrorRepr((string? Code, string? Message) error) => $"({Py.Repr(error.Code)}, {Py.Repr(error.Message)})";

    /// <summary>A response's members, as boto3's dict without <c>ResponseMetadata</c>.</summary>
    private static Dictionary<string, object?> Answer(object response) =>
        response.GetType().GetProperties()
            .Where(p => p.DeclaringType == response.GetType() && p.GetValue(response) is not null)
            .ToDictionary(p => p.Name, p => p.GetValue(response));

    private static void WriteJson(StringBuilder builder, JsonNode? node, string itemSeparator, string keySeparator)
    {
        switch (node)
        {
            case null:
                builder.Append("null");
                break;
            case JsonObject obj:
            {
                builder.Append('{');
                var first = true;
                foreach (var (key, value) in obj)
                {
                    if (!first)
                    {
                        builder.Append(itemSeparator);
                    }

                    first = false;
                    WriteString(builder, key);
                    builder.Append(keySeparator);
                    WriteJson(builder, value, itemSeparator, keySeparator);
                }

                builder.Append('}');
                break;
            }

            case JsonArray array:
            {
                builder.Append('[');
                for (var i = 0; i < array.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(itemSeparator);
                    }

                    WriteJson(builder, array[i], itemSeparator, keySeparator);
                }

                builder.Append(']');
                break;
            }

            case JsonValue value when value.GetValueKind() == JsonValueKind.String:
                WriteString(builder, value.GetValue<string>());
                break;
            default:
                builder.Append(node.ToJsonString());
                break;
        }
    }

    /// <summary>A JSON string as Python's <c>json.dumps</c> writes it (<c>ensure_ascii</c>).</summary>
    private static void WriteString(StringBuilder builder, string text)
    {
        builder.Append('"');
        foreach (var c in text)
        {
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (c < 0x20 || c > 0x7e)
                    {
                        builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        builder.Append('"');
    }
}

/// <summary>
/// What <c>_get_policy_or_code</c> answers: GetResourcePolicy's <c>{Policy, RevisionId}</c> when a
/// policy is served, else the refusal's code and message (some checks keep only the code).
/// </summary>
public sealed record PolicyAnswer(string? Policy, string? RevisionId, string? Code, string? Message)
{
    /// <summary><c>isinstance(got, dict)</c>: a policy was served.</summary>
    public bool IsPolicy => Policy is not null;

    /// <summary>The served document, parsed (<c>json.loads(got["Policy"])</c>).</summary>
    public JsonNode Document => ResourcePolicyChecks.Loads(Policy ?? throw FidelityAssert.Fail($"no policy was served: {Repr()}"));

    /// <summary>The refusal as the checks whose helper keeps the message compare it.</summary>
    public (string? Code, string? Message) Error => (Code, Message);

    /// <summary>The answer's repr where the helper returns the dict or the bare code.</summary>
    public string Repr() => IsPolicy
        ? Py.Repr(new Dictionary<string, object?> { ["Policy"] = Policy, ["RevisionId"] = RevisionId })
        : Py.Repr(Code);

    /// <summary>The answer's repr where the helper returns the dict or the (code, message) pair.</summary>
    public string ReprWithMessage() => IsPolicy ? Repr() : ResourcePolicyChecks.ErrorRepr((Code, Message));
}
