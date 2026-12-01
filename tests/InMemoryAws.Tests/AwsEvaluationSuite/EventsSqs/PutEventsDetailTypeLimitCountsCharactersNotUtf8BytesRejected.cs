// Translated from behavioral/events__sqs/check_put_events_detail_type_limit_counts_characters_not_utf8_bytes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-events-detail-type-limit-counts-characters-not-utf8-bytes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class PutEventsDetailTypeLimitCountsCharactersNotUtf8BytesRejected
{
    private const string Check = "put-events-detail-type-limit-counts-characters-not-utf8-bytes-rejected";
    private const int MaxChars = 128;
    private const double RouteWaitS = 120.0;
    private static readonly (string, string) TooLong = ("InvalidArgument", $"Parameter DetailType is not valid. Reason: DetailType can't have more than {MaxChars} characters.");

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    /// <summary>
    /// PutEvents limits DetailType to 128 characters, not bytes: 128 two-byte characters are accepted
    /// and delivered intact, while 129 fail that entry alone and never reach the rule's target.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-events-detail-type-limit-counts-characters-not-utf8-bytes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;

        var bus = FidelityContext.UniqueName("sim2real-behav-dtbus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-behav-dtq-"), Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        var source = FidelityContext.UniqueName("sim2real.detailtype.");
        var rule = FidelityContext.UniqueName("sim2real-behav-dtrule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            State = RuleState.ENABLED,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(source) }),
        })).RuleArn;
        ctx.OnCleanup(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);
        var added = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "dt-q", Arn = queueArn }] });
        ctx.OnCleanup(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["dt-q"] }));
        Ensure(added.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(added)}");

        // Wait until the rule routes, so a missing delivery below is not a cold start.
        var warm = FidelityContext.UniqueName("warm-");
        var deadline = FidelityTime.StartNew();
        var seen = new List<JsonObject>();
        while (!seen.Any(b => Mark(b) == warm))
        {
            Ensure(deadline.Elapsed.TotalSeconds < RouteWaitS, $"the rule routed nothing within {Repr(RouteWaitS)}s");
            await events.PutEventsAsync(new PutEventsRequest
            {
                Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = "warm", Detail = Dumps(new JsonObject { ["mark"] = warm }) }],
            });
            var window = FidelityTime.StartNew();
            while (window.Elapsed.TotalSeconds < 10.0 && !seen.Any(b => Mark(b) == warm))
            {
                seen.AddRange(await DrainOnce(ctx, url));
            }
        }

        var atLimit = new string('é', MaxChars);
        var overLimit = new string('é', MaxChars + 1);
        Ensure(Encoding.UTF8.GetByteCount(atLimit) == 2 * MaxChars, "the at-limit DetailType must exceed 128 bytes");
        var marks = new Dictionary<string, string> { ["at"] = FidelityContext.UniqueName("at-"), ["over"] = FidelityContext.UniqueName("over-") };
        var sent = FidelityTime.StartNew();
        var answer = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries =
            [
                new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = atLimit, Detail = Dumps(new JsonObject { ["mark"] = marks["at"] }) },
                new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = overLimit, Detail = Dumps(new JsonObject { ["mark"] = marks["over"] }) },
            ],
        });
        var results = answer.Entries;
        Ensure(
            answer.FailedEntryCount == 1 && results.Count == 2,
            $"exactly the 129-character entry must fail, got FailedEntryCount {Repr(answer.FailedEntryCount)} and results {EntriesRepr(answer)}");
        Ensure(
            Uuid().IsMatch(results[0].EventId ?? "None") && results[0].ErrorCode is null,
            $"a DetailType of {MaxChars} two-byte characters must be accepted with a UUID EventId, got {Repr(EntryRepr(results[0]))}");
        var got = (results[1].ErrorCode, results[1].ErrorMessage);
        Ensure(
            got == TooLong && results[1].EventId is null,
            $"a DetailType of {MaxChars + 1} characters must fail with {Repr(TooLong)}, got {Repr(EntryRepr(results[1]))}");

        var delivered = new List<JsonObject>();
        while (!delivered.Any(b => Mark(b) == marks["at"]))
        {
            Ensure(sent.Elapsed.TotalSeconds < RouteWaitS, $"the accepted entry never reached the queue; saw {delivered.Count} message(s)");
            delivered.AddRange(await DrainOnce(ctx, url));
        }

        var latency = sent.Elapsed.TotalSeconds;
        var atEvent = delivered.First(b => Mark(b) == marks["at"]);
        var atType = atEvent["detail-type"]!.GetValue<string>();
        var atId = atEvent["id"]!.GetValue<string>();
        Ensure(
            (atType, atId) == (atLimit, results[0].EventId),
            $"the accepted event arrived with detail-type of {atType.Length} characters and id {Repr(atId)}; expected its {MaxChars} characters and the returned EventId");

        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            delivered.AddRange(await DrainOnce(ctx, url));
        }

        var refused = delivered.Where(b => Mark(b) == marks["over"]).ToList();
        Ensure(refused.Count == 0, $"{refused.Count} copy(ies) of the failed 129-character entry were delivered");

        // A second observable: the queue holds nothing the receives above did not take.
        var depth = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url,
            AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        Ensure(
            (depth.GetValueOrDefault("ApproximateNumberOfMessages"), depth.GetValueOrDefault("ApproximateNumberOfMessagesNotVisible")) == ("0", "0"),
            $"the queue still holds messages after every delivery was taken: {Repr(depth)}");
    }

    private static string? Mark(JsonObject body) => body["detail"]?["mark"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>One receive; every message returned is deleted and its body parsed.</summary>
    private static async Task<List<JsonObject>> DrainOnce(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
        foreach (var m in got)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return [.. got.Select(m => Parse(m.Body))];
    }
}
