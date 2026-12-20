using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the wildcard and filter-limit checks share: Python's <c>json.dumps</c> of a policy (its text
/// is quoted back in refusals), the subscription's stored filter policy, the envelope bodies one
/// receive returns, and the final drained-queue check (<c>_assert_drained</c>, delayed messages included).
/// </summary>
public static partial class SnsFidelity
{
    /// <summary>
    /// <c>json.dumps(node)</c>: separators <c>", "</c> and <c>": "</c>, or <c>","</c> and <c>":"</c>
    /// with <paramref name="compact"/>, non-ASCII escaped as <c>ensure_ascii</c> does. Numbers keep the
    /// text they were parsed from, so build policies with <see cref="JsonNode.Parse(string, JsonNodeOptions?, System.Text.Json.JsonDocumentOptions)"/>.
    /// </summary>
    public static string PyDumps(JsonNode? node, bool compact = false)
    {
        var builder = new StringBuilder();
        WriteDumps(builder, node, compact ? "," : ", ", compact ? ":" : ": ");
        return builder.ToString();
    }

    private static void WriteDumps(StringBuilder builder, JsonNode? node, string itemSeparator, string keySeparator)
    {
        switch (node)
        {
            case null:
                builder.Append("null");
                break;
            case JsonObject o:
                builder.Append('{');
                var firstKey = true;
                foreach (var (key, value) in o)
                {
                    if (!firstKey)
                    {
                        builder.Append(itemSeparator);
                    }

                    firstKey = false;
                    WriteDumpsString(builder, key);
                    builder.Append(keySeparator);
                    WriteDumps(builder, value, itemSeparator, keySeparator);
                }

                builder.Append('}');
                break;
            case JsonArray a:
                builder.Append('[');
                for (var i = 0; i < a.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(itemSeparator);
                    }

                    WriteDumps(builder, a[i], itemSeparator, keySeparator);
                }

                builder.Append(']');
                break;
            case JsonValue v when v.TryGetValue<string>(out var s):
                WriteDumpsString(builder, s);
                break;
            default:
                builder.Append(node.ToJsonString());
                break;
        }
    }

    private static void WriteDumpsString(StringBuilder builder, string s)
    {
        builder.Append('"');
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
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

    /// <summary>The subscription's <c>FilterPolicy</c>, parsed: <c>json.loads(...["FilterPolicy"])</c>.</summary>
    public static async Task<JsonNode?> StoredFilterPolicy(FidelityContext ctx, string subscriptionArn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return JsonNode.Parse((await ctx.Sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest
        {
            SubscriptionArn = subscriptionArn,
        })).Attributes["FilterPolicy"]);
    }

    /// <summary>
    /// <c>_bodies</c>: the envelope <c>Message</c> of each message one receive (long-polling
    /// <paramref name="waitSeconds"/>) returns, each deleted once read.
    /// </summary>
    public static async Task<List<string>> EnvelopeMessages(FidelityContext ctx, string url, int waitSeconds = 2) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds)).Select(m => (string)JsonNode.Parse(m.Body)!["Message"]!).ToList();

    /// <summary>
    /// <c>_assert_drained</c>: a final receive (5 s) finds nothing and the queue counts no visible,
    /// in-flight or delayed message.
    /// </summary>
    public static async Task AssertEnvelopeQueueDrained(FidelityContext ctx, string url, string label)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var left = await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 });
        var late = (left.Messages ?? []).Select(m => (string)JsonNode.Parse(m.Body)!["Message"]!).ToList();
        Ensure(late.Count == 0, $"{label}: a final receive still found {Py.Repr(late)}");
        List<string> names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible", "ApproximateNumberOfMessagesDelayed"];
        var counts = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = names })).Attributes;
        Ensure(names.All(n => counts.GetValueOrDefault(n) == "0"), $"{label}: the queue still counts messages {Py.Repr(counts)}");
    }

    /// <summary>A dict of sets as Python prints it: <c>{'glob': {'a', 'b'}, 'twin': set()}</c> (members sorted).</summary>
    public static string ReprSets(Dictionary<string, HashSet<string>> sets)
    {
        ArgumentNullException.ThrowIfNull(sets);
        return "{" + string.Join(", ", sets.Select(kv => $"{Py.Repr(kv.Key)}: " +
            (kv.Value.Count == 0 ? "set()" : "{" + string.Join(", ", kv.Value.Order(StringComparer.Ordinal).Select(v => Py.Repr(v))) + "}"))) + "}";
    }

    /// <summary>A String-typed SNS message attribute.</summary>
    public static Amazon.SimpleNotificationService.Model.MessageAttributeValue StringAttribute(string value) =>
        new() { DataType = "String", StringValue = value };
}
