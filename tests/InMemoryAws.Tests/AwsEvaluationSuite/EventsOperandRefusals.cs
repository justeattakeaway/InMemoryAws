using System.Text.Json.Nodes;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What v1.0.4's <c>*-operand-that-is-not-a-*-rejected-and-no-rule-created</c> checks each define for
/// themselves: the one-operator pattern (<c>_pattern</c>), the TestEventPattern envelope
/// (<c>_event</c>), the exact refusal text with Jackson's column (<c>_expected_message</c> and its
/// twins), and the <c>(code, message)</c> of a refused call (<c>_refusal</c> and its twins).
/// </summary>
public static class EventsOperandRefusals
{
    /// <summary><c>json.dumps({"detail": {field: [{op: operand}]}})</c>.</summary>
    public static string Pattern(string field, string op, JsonNode? operand) =>
        Dumps(new JsonObject { ["detail"] = new JsonObject { [field] = new JsonArray(new JsonObject { [op] = operand?.DeepClone() }) } });

    /// <summary>A complete envelope (version, id, detail-type, source, account, time, region, resources) around <paramref name="detail"/>.</summary>
    public static string Event(FidelityContext ctx, string id, string detailType, string source, string time, JsonNode? detail)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Dumps(new JsonObject
        {
            ["version"] = "0",
            ["id"] = id,
            ["detail-type"] = detailType,
            ["source"] = source,
            ["account"] = ctx.Account,
            ["time"] = time,
            ["region"] = ctx.Region,
            ["resources"] = new JsonArray(),
            ["detail"] = detail?.DeepClone(),
        });
    }

    /// <summary>
    /// The InvalidEventPatternException text for <paramref name="body"/>: <paramref name="reason"/>,
    /// then the parser's 1-based column, <paramref name="past"/> characters past the operand's first
    /// character (found after <c>"op"</c>).
    /// </summary>
    public static string Message(string body, string op, JsonNode? operand, string reason, int past)
    {
        ArgumentNullException.ThrowIfNull(body);
        var start = body.IndexOf(Dumps(operand), body.IndexOf($"\"{op}\"", StringComparison.Ordinal) + op.Length + 2, StringComparison.Ordinal);
        return $"Event pattern is not valid. Reason: {reason}\n at [Source: (String)\"{body}\"; line: 1, column: {start + 1 + past}]";
    }

    /// <summary>
    /// <c>(code, message)</c> of the error <paramref name="call"/> raises; a success runs
    /// <paramref name="onSuccess"/> and fails the check with <paramref name="unexpected"/>.
    /// </summary>
    public static async Task<(string? Code, string? Message)> Refusal<T>(Func<Task<T>> call, Action onSuccess, Func<T, string> unexpected)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(unexpected);
        var (result, error) = await FidelityContext.Capture(call);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        onSuccess();
        throw Fail(unexpected(result!));
    }

    /// <summary><c>json.dumps(value)</c> of a value from the check's table, given as JSON.</summary>
    public static string Key(string json) => Dumps(JsonNode.Parse(json));

    /// <summary>A verdict table as Python prints <c>{json.dumps(v): bool}</c>.</summary>
    public static string ReprVerdicts(IEnumerable<KeyValuePair<string, bool?>> verdicts) =>
        "{" + string.Join(", ", verdicts.Select(kv => $"{ReprStr(kv.Key)}: {Repr(kv.Value)}")) + "}";
}
