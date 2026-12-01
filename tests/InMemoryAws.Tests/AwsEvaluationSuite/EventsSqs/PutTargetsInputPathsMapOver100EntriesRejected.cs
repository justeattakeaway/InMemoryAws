// Translated from behavioral/events__sqs/check_put_targets_input_paths_map_over_100_entries_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-targets-input-paths-map-over-100-entries-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsInputPathsMapOver100EntriesRejected
{
    private const string Check = "put-targets-input-paths-map-over-100-entries-rejected";
    private const string Head = "1 validation error detected: Value '{";
    private const string Tail =
        "}' at 'targets.1.member.inputTransformer.inputPathsMap' failed to satisfy constraint: " +
        "Member must have length less than or equal to 100";

    private static Dictionary<string, string> Paths(int n) =>
        Enumerable.Range(0, n).ToDictionary(i => $"f{i:000}", i => $"$.detail.f{i:000}");

    /// <summary>The <c>key=value</c> pairs the message echoes between its fixed text, or null if it does not.</summary>
    private static Dictionary<string, string>? EchoedMap(string message)
    {
        if (!(message.StartsWith(Head, StringComparison.Ordinal) && message.EndsWith(Tail, StringComparison.Ordinal)))
        {
            return null;
        }

        var inner = message[Head.Length..^Tail.Length];
        var pairs = new Dictionary<string, string>();
        foreach (var item in inner.Split(", "))
        {
            var at = item.IndexOf('=', StringComparison.Ordinal);
            if (at < 0 || pairs.ContainsKey(item[..at]))
            {
                return null;
            }

            pairs[item[..at]] = item[(at + 1)..];
        }

        return pairs;
    }

    /// <summary>
    /// PutTargets refuses an InputTransformer whose InputPathsMap holds 101 entries, echoing every
    /// entry it was sent, and stores nothing for that target; 100 entries and an empty map are accepted
    /// and ListTargetsByRule reads back only those two targets.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-targets-input-paths-map-over-100-entries-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-evpathmap-");

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = $"{stem}-q", Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        var bus = $"{stem}-bus";
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var rule = $"{stem}-rule";
        await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = "{\"source\":[\"com.example.inventory\"]}" });
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["at-limit", "no-paths"] }), NotFound));

        var over = Paths(101);
        var (code, message) = await Refusal(
            () => events.PutTargetsAsync(new PutTargetsRequest
            {
                Rule = rule,
                EventBusName = bus,
                Targets = [new Target { Id = "over-limit", Arn = queueArn, InputTransformer = new InputTransformer { InputPathsMap = over, InputTemplate = "\"<f000>\"" } }],
            }),
            answer => $"PutTargets with 101 InputPathsMap entries was accepted: {FailedTargets(answer)}");
        message ??= "";
        Ensure(code == "ValidationException", $"101 entries were refused with {Repr(code)}: {Repr(message[..Math.Min(300, message.Length)])}");

        // AWS echoes the map in an order of its own: the text around it is exact, the entries unordered.
        Ensure(
            message.StartsWith(Head, StringComparison.Ordinal) && message.EndsWith(Tail, StringComparison.Ordinal),
            $"the refusal does not read {Repr(Head)}<entries>{Repr(Tail)}; it reads {Repr(message[..Math.Min(300, message.Length)])}");
        var echoed = EchoedMap(message);
        Ensure(echoed is not null, $"the echoed entries do not parse as key=value pairs: {Repr(message[..Math.Min(300, message.Length)])}");
        Ensure(
            echoed.Count == over.Count && echoed.All(kv => over.GetValueOrDefault(kv.Key) == kv.Value),
            $"the refusal echoes {echoed.Count} entries, of which {echoed.Count(kv => over.GetValueOrDefault(kv.Key) == kv.Value)} match the 101 sent");

        var atLimit = Paths(100);
        foreach (var target in new[]
        {
            new Target { Id = "at-limit", Arn = queueArn, InputTransformer = new InputTransformer { InputPathsMap = atLimit, InputTemplate = "\"<f000>-<f099>\"" } },
            new Target { Id = "no-paths", Arn = queueArn, InputTransformer = new InputTransformer { InputPathsMap = [], InputTemplate = "\"fixed\"" } },
        })
        {
            var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [target] });
            Ensure(put.FailedEntryCount == 0 && put.FailedEntries is { Count: 0 }, $"PutTargets of {Repr(target.Id)} answered {Repr(put.FailedEntryCount)} {FailedTargets(put)}");
        }

        var stored = (await Targets(ctx, rule, bus)).ToDictionary(t => t.Id);
        Ensure(Sorted(stored.Keys).SequenceEqual(["at-limit", "no-paths"]), $"the rule holds targets {Repr(Sorted(stored.Keys))}");
        var kept = stored["at-limit"].InputTransformer;
        Ensure(
            kept?.InputTemplate == "\"<f000>-<f099>\"" && kept.InputPathsMap is { } map && map.Count == 100 && map.All(kv => atLimit.GetValueOrDefault(kv.Key) == kv.Value),
            $"the 100-entry target reads back with {kept?.InputPathsMap?.Count ?? 0} entries");
        var empty = stored["no-paths"].InputTransformer;
        Ensure(
            empty?.InputTemplate == "\"fixed\"" && empty.InputPathsMap is { Count: 0 },
            $"the empty-map target reads back as {Repr(empty is null ? null : new Dictionary<string, object?> { ["InputPathsMap"] = empty.InputPathsMap, ["InputTemplate"] = empty.InputTemplate })}");
    }
}
