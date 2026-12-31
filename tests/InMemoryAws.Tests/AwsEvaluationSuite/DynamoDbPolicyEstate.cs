using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the <c>ddb-rbp-*</c> checks share: a table with a resource policy and a role that reads and writes
/// it. The Python files each inline the same helpers. Import with <c>using static</c>.
/// </summary>
public static class DynamoDbPolicyEstate
{
    /// <summary>
    /// A resource-policy put is ASYNCHRONOUS on real AWS: GetResourcePolicy answers
    /// PolicyNotFoundException for about 2 s after the put returns a RevisionId, and a further put or
    /// delete on the same table answers ResourceInUseException for about 15 s (measured, us-west-2).
    /// Every wait polls its condition within this bound; none is a fixed sleep.
    /// </summary>
    private const int SettleDeadlineS = 180;

    /// <summary>
    /// A just-created IAM role or user is refused as "Invalid principal" by PutResourcePolicy, and is
    /// not assumable / not yet honoured by DynamoDB, for some seconds (measured ~8 s for the principal,
    /// up to minutes for authorization). No API reports either as converged, so the first use retries
    /// the specific refusal within this bound -- never a fixed sleep.
    /// </summary>
    private const int IamDeadlineS = 240;

    /// <summary>One-statement policy: one principal, item actions, the resource.</summary>
    public static JsonObject Doc(FidelityContext ctx, string arn, IEnumerable<string> actions, string? principal = null, string effect = "Allow")
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = effect,
                ["Principal"] = new JsonObject { ["AWS"] = principal ?? $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = new JsonArray([.. actions.Select(action => (JsonNode)action)]),
                ["Resource"] = arn,
            }),
        };
    }

    /// <summary>
    /// A policy document with every list-or-scalar field as a sorted list. AWS re-serialises a stored
    /// policy (a one-element Action list becomes a bare string).
    /// </summary>
    public static JsonObject Canon(JsonNode? doc)
    {
        static JsonArray AsList(JsonNode? value) => value is JsonArray list
            ? new JsonArray([.. list.Select(x => x!.GetValue<string>()).Order(StringComparer.Ordinal).Select(x => (JsonNode)x)])
            : new JsonArray(value?.DeepClone());

        var canon = doc!.DeepClone().AsObject();
        var statements = canon["Statement"] is JsonArray several ? several.Select(s => s!.DeepClone().AsObject()) : [canon["Statement"]!.DeepClone().AsObject()];
        var sorted = new List<JsonObject>();
        foreach (var statement in statements)
        {
            foreach (var key in new[] { "Action", "NotAction", "Resource", "NotResource" })
            {
                if (statement.ContainsKey(key))
                {
                    statement[key] = AsList(statement[key]);
                }
            }

            if (statement["Principal"] is JsonObject principal)
            {
                statement["Principal"] = new JsonObject(principal.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)AsList(p.Value))));
            }

            sorted.Add(statement);
        }

        canon["Statement"] = new JsonArray([.. sorted.OrderBy(IamFidelity.DumpsSorted, StringComparer.Ordinal)]);
        return canon;
    }

    /// <summary>An on-demand table, ACTIVE, with its delete registered before anything else can fail.</summary>
    public static async Task<TableDescription> MakeTable(FidelityContext ctx, string name, string check)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var ddb = ctx.Dynamo;
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Amazon.DynamoDBv2.Model.Tag { Key = "sim2real", Value = check }],
        });
        ctx.OnCleanup(() => DeleteTable(ddb, name));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 60);
        return (await ddb.DescribeTableAsync(name)).Table;
    }

    /// <summary>A table with a policy update still pending answers ResourceInUseException; retry, bounded.</summary>
    private static async Task DeleteTable(AmazonDynamoDBClient ddb, string name)
    {
        var deadline = FidelityTime.Monotonic() + SettleDeadlineS;
        while (true)
        {
            var error = await FidelityContext.CaptureError(() => ddb.DeleteTableAsync(name));
            if (error is null || error.Code == "ResourceNotFoundException")
            {
                return;
            }

            if (error.Code != "ResourceInUseException" || FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"could not delete table {name}: {error}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }
    }

    /// <summary>
    /// PutResourcePolicy (retried while a previous update is pending), then polled until GET serves the
    /// returned revision. Returns that RevisionId.
    /// </summary>
    public static async Task<string> PutPolicy(AmazonDynamoDBClient ddb, string arn, JsonNode doc)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var policy = IamFidelity.Dumps(doc);
        var deadline = FidelityTime.Monotonic() + SettleDeadlineS;
        while (true)
        {
            var (response, error) = await FidelityContext.Capture(() => ddb.PutResourcePolicyAsync(new PutResourcePolicyRequest { ResourceArn = arn, Policy = policy }));
            if (error is null)
            {
                await AwaitRevision(ddb, arn, response!.RevisionId);
                return response.RevisionId;
            }

            if (error.Code != "ResourceInUseException" || FidelityTime.Monotonic() >= deadline)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary><see cref="PutPolicy"/>, also retrying the ValidationException a not-yet-propagated principal raises.</summary>
    public static async Task<string> PutPolicyNewPrincipal(AmazonDynamoDBClient ddb, string arn, JsonNode doc)
    {
        var deadline = FidelityTime.Monotonic() + IamDeadlineS;
        while (true)
        {
            var (revision, error) = await FidelityContext.Capture(() => PutPolicy(ddb, arn, doc));
            if (error is null)
            {
                return revision!;
            }

            if (error.Code != "ValidationException"
                || error.Message?.Contains("principal", StringComparison.OrdinalIgnoreCase) != true
                || FidelityTime.Monotonic() >= deadline)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }
    }

    /// <summary>GetResourcePolicy, once it serves <paramref name="revision"/>.</summary>
    public static async Task<GetResourcePolicyResponse> AwaitRevision(AmazonDynamoDBClient ddb, string arn, string revision)
    {
        var deadline = FidelityTime.Monotonic() + SettleDeadlineS;
        object? last = null;
        while (FidelityTime.Monotonic() < deadline)
        {
            var (response, error) = await FidelityContext.Capture(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn }));
            if (response?.RevisionId == revision)
            {
                return response;
            }

            last = error?.Code ?? (object?)response;
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail(
            $"revision {Py.Repr(revision)} of the policy on {arn} was never served by GetResourcePolicy within {SettleDeadlineS}s; last answer {Py.Repr(last)}");
    }

    /// <summary>Poll until GetResourcePolicy stops serving a document; return the code it then raises.</summary>
    public static async Task<string?> AwaitNoPolicy(AmazonDynamoDBClient ddb, string arn)
    {
        var deadline = FidelityTime.Monotonic() + SettleDeadlineS;
        GetResourcePolicyResponse? last = null;
        while (FidelityTime.Monotonic() < deadline)
        {
            (last, var error) = await FidelityContext.Capture(() => ddb.GetResourcePolicyAsync(new GetResourcePolicyRequest { ResourceArn = arn }));
            if (error is not null)
            {
                return error.Code;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail($"GetResourcePolicy on {arn} still served {Py.Repr(last)} {SettleDeadlineS}s after the policy was removed");
    }

    /// <summary>A role this account can assume, optionally with one inline identity policy. Returns its ARN.</summary>
    public static async Task<string> MakeRole(FidelityContext ctx, string label, string check, JsonNode? inlinePolicy = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName($"sim2real-rbp-{label}-");
        var trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var role = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = IamFidelity.Dumps(trust),
            Tags = [new Amazon.IdentityManagement.Model.Tag { Key = "sim2real", Value = check }],
        })).Role;
        ctx.OnCleanup(() => DeleteRole(iam, name));
        if (inlinePolicy is not null)
        {
            await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = name, PolicyName = "identity", PolicyDocument = IamFidelity.Dumps(inlinePolicy) });
        }

        return role.Arn;
    }

    private static Task DeleteRole(AmazonIdentityManagementServiceClient iam, string name) => IamFidelity.Ignore(
        async () =>
        {
            foreach (var policy in (await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = name })).PolicyNames ?? [])
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = policy });
            }

            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
        },
        "NoSuchEntity");

    /// <summary>
    /// A dynamodb client on a NEW session of <paramref name="roleArn"/>, and the session's ARN; AccessDenied
    /// retried while the role propagates. Always new: DynamoDB caches an authorization decision per session
    /// after a policy change.
    /// </summary>
    public static async Task<(AmazonDynamoDBClient Client, string Principal)> AsRole(FidelityContext ctx, string roleArn, string? sessionName = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var deadline = FidelityTime.Monotonic() + IamDeadlineS;
        AssumeRoleResponse assumed;
        while (true)
        {
            var (response, error) = await FidelityContext.Capture(() => ctx.Sts.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = sessionName ?? FidelityContext.UniqueName("sim2real-rbp-"),
                DurationSeconds = 3600,
            }));
            if (error is null)
            {
                assumed = response!;
                break;
            }

            if (error.Code?.StartsWith("AccessDenied", StringComparison.Ordinal) != true || FidelityTime.Monotonic() >= deadline)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }

        var credentials = assumed.Credentials;
        var session = ctx.DynamoClient(credentials: new SessionAWSCredentials(credentials.AccessKeyId, credentials.SecretAccessKey, credentials.SessionToken));

        // A session token minted milliseconds ago can be answered UnrecognizedClientException by
        // DynamoDB (measured). Any OTHER answer -- success or an authorization refusal -- proves the
        // token is recognised, so warm up on that, bounded, before the session is graded.
        while (true)
        {
            var error = await FidelityContext.CaptureError(() => session.DescribeLimitsAsync(new DescribeLimitsRequest()));
            if (error?.Code != "UnrecognizedClientException" || FidelityTime.Monotonic() >= deadline)
            {
                return (session, assumed.AssumedRoleUser.Arn);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// The call's answer, retried while authorization has not converged, bounded: a fresh session token is
    /// intermittently UnrecognizedClientException on DynamoDB for seconds after AssumeRole returns, even
    /// after another call on it was recognised (measured).
    /// </summary>
    public static async Task<T> UntilAllowed<T>(Func<Task<T>> call, string description)
        where T : class
    {
        var deadline = FidelityTime.Monotonic() + IamDeadlineS;
        while (true)
        {
            var (response, error) = await FidelityContext.Capture(call);
            if (error is null)
            {
                return response!;
            }

            if (error.Code is not ("AccessDeniedException" or "UnrecognizedClientException") || FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{description} refused (retried within {IamDeadlineS}s): {error}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }
    }

    /// <summary>
    /// (code, message) of the call's refusal; raises if it SUCCEEDS. UnrecognizedClientException (a session
    /// token not yet propagated) is retried, bounded.
    /// </summary>
    public static async Task<(string? Code, string Message)> Denied<T>(Func<Task<T>> call)
        where T : class
    {
        var deadline = FidelityTime.Monotonic() + IamDeadlineS;
        while (true)
        {
            var (response, error) = await FidelityContext.Capture(call);
            if (error is null)
            {
                throw Fail($"the call was expected to be refused but succeeded: {Py.Repr(response)}");
            }

            if (error.Code != "UnrecognizedClientException" || FidelityTime.Monotonic() >= deadline)
            {
                return (error.Code, error.Message ?? "");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Polls the call until it is refused; returns (code, message). Bounded.</summary>
    public static async Task<(string? Code, string Message)> UntilDenied<T>(Func<Task<T>> call, string description)
        where T : class
    {
        var deadline = FidelityTime.Monotonic() + IamDeadlineS;
        object? last = null;
        while (FidelityTime.Monotonic() < deadline)
        {
            var (response, error) = await FidelityContext.Capture(call);
            if (error is not null && error.Code != "UnrecognizedClientException")
            {
                return (error.Code, error.Message ?? "");
            }

            last = error is null ? response : error.ToString();
            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }

        throw Fail($"{description} was never refused within {IamDeadlineS}s: {Py.Repr(last)}");
    }
}
