// Translated from behavioral/events__sqs/check_fifo_target_with_constant_input_delivers_repeated_events_once.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.fifo-target-with-constant-input-delivers-repeated-events-once</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTargetWithConstantInputDeliversRepeatedEventsOnce
{
    private const string Check = "fifo-target-with-constant-input-delivers-repeated-events-once";
    private const string Source = "sim2real.fifo-const";
    private const string Constant = """{"signal":"refresh-cache"}""";

    /// <summary>
    /// A FIFO target given a constant Input sends the same body for every event, so content-based
    /// deduplication keeps one message while a full-envelope twin on the same rule receives each event.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.fifo-target-with-constant-input-delivers-repeated-events-once")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-fifoconst-bus-");
        var rule = FidelityContext.UniqueName("sim2real-fifoconst-rule-");

        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var ruleArn = (await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source) }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var (constUrl, constArn) = await FifoQueue(ctx, FidelityContext.UniqueName("sim2real-fifoconst-c-") + ".fifo", ruleArn);
        var (fullUrl, fullArn) = await FifoQueue(ctx, FidelityContext.UniqueName("sim2real-fifoconst-f-") + ".fifo", ruleArn);
        var put = await ev.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets =
            [
                new Target { Id = "constant", Arn = constArn, Input = Constant, SqsParameters = new SqsParameters { MessageGroupId = "g" } },
                new Target { Id = "envelope", Arn = fullArn, SqsParameters = new SqsParameters { MessageGroupId = "g" } },
            ],
        });
        ctx.OnCleanup(Teardown(() => ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["constant", "envelope"] }), NotFound));
        Ensure(put.FailedEntryCount == 0, $"PutTargets failed entries: {Repr(put.FailedEntryCount)}");

        var sent = new List<string>();
        var envelopeIds = new HashSet<string>();
        var constantMsgs = new List<(string Body, string DedupId)>();
        var latency = 0.0;

        // A rule this new may not route yet, so fresh events are sent until the envelope twin has two
        // distinct events and the constant target has delivered at least once.
        for (var n = 0; n < 10; n++)
        {
            var start = FidelityTime.StartNew();
            var resp = await ev.PutEventsAsync(new PutEventsRequest
            {
                Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = "cache.stale", Detail = Dumps(new JsonObject { ["seq"] = n }) }],
            });
            Ensure(resp.FailedEntryCount == 0, $"PutEvents refused the entry: {EntriesRepr(resp)}");
            var eventId = resp.Entries[0].EventId;
            sent.Add(eventId);
            while (start.Elapsed.TotalSeconds < 15.0 && !envelopeIds.Contains(eventId))
            {
                envelopeIds.UnionWith((await Receive(ctx, fullUrl)).Select(m => JsonNode.Parse(m.Body)!["id"]!.GetValue<string>()));
                constantMsgs.AddRange(await Receive(ctx, constUrl));
            }

            latency = Math.Max(latency, start.Elapsed.TotalSeconds);
            if (envelopeIds.Count >= 2 && constantMsgs.Count > 0)
            {
                break;
            }
        }

        Ensure(envelopeIds.Count >= 2, $"the envelope twin received {envelopeIds.Count} distinct event(s)");
        Ensure(envelopeIds.All(sent.Contains), "the envelope twin received an event id no PutEvents returned");

        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            constantMsgs.AddRange(await Receive(ctx, constUrl));
        }

        Ensure(
            constantMsgs.Count == 1,
            $"the constant-input queue received {constantMsgs.Count} message(s) for {envelopeIds.Count} delivered events, expected exactly 1");
        var (body, dedupId) = constantMsgs[0];
        Ensure(PyEqual(JsonNode.Parse(body), JsonNode.Parse(Constant)), $"constant target delivered {Repr(body)}");
        Ensure(
            dedupId == Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body))),
            $"deduplication id {Repr(dedupId)} is not the SHA-256 of the constant body");
    }

    /// <summary>A content-deduplicated FIFO queue whose policy lets the rule send to it; (url, arn).</summary>
    private static async Task<(string Url, string Arn)> FifoQueue(FidelityContext ctx, string name, string ruleArn)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        await AllowEventBridge(ctx, url, arn, ruleArn);
        return (url, arn);
    }

    /// <summary>One short receive; returns (body, dedup id) pairs and deletes what it read.</summary>
    private static async Task<List<(string Body, string DedupId)>> Receive(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url,
            MaxNumberOfMessages = 10,
            WaitTimeSeconds = 1,
            MessageSystemAttributeNames = ["MessageDeduplicationId"],
        });
        var output = new List<(string, string)>();
        foreach (var msg in resp.Messages ?? [])
        {
            output.Add((msg.Body, msg.Attributes["MessageDeduplicationId"]));
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
        }

        return output;
    }
}
