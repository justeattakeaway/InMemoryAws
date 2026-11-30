// Translated from behavioral/events__sqs/check_standard_and_fifo_queue_targets_receive_the_same_json_envelope.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.standard-and-fifo-queue-targets-receive-the-same-json-envelope</summary>
[Category("AwsEvaluationSuite")]
public sealed class StandardAndFifoQueueTargetsReceiveTheSameJsonEnvelope
{
    private const string Check = "standard-and-fifo-queue-targets-receive-the-same-json-envelope";
    private const double DeliveryWaitS = 120.0;
    private static readonly HashSet<string> EnvelopeKeys = ["version", "id", "detail-type", "source", "account", "time", "region", "resources", "detail"];

    /// <summary>
    /// One event routed to a standard and a FIFO queue arrives in both as the identical raw JSON
    /// envelope; the FIFO copy carries the target's group id and a content-based deduplication id.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.standard-and-fifo-queue-targets-receive-the-same-json-envelope")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var sqs = ctx.Sqs;

        var bus = FidelityContext.UniqueName("sim2real-xsvc-envbus-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var rule = FidelityContext.UniqueName("sim2real-xsvc-envrule-");
        var ruleArn = (await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            State = RuleState.ENABLED,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray("sim2real.envelope") }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var stdUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-xsvc-envstd-"), Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = stdUrl }), QueueGone));
        var fifoUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-xsvc-envfifo-") + ".fifo",
            Tags = new() { ["sim2real"] = Check },
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = fifoUrl }), QueueGone));
        var arns = new Dictionary<string, string>();
        foreach (var url in new[] { stdUrl, fifoUrl })
        {
            arns[url] = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
            await AllowEventBridge(ctx, url, arns[url], ruleArn);
        }

        const string group = "orders-west";
        var put = await ev.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets =
            [
                new Target { Id = "standard", Arn = arns[stdUrl] },
                new Target { Id = "fifo", Arn = arns[fifoUrl], SqsParameters = new SqsParameters { MessageGroupId = group } },
            ],
        });
        ctx.OnCleanup(Teardown(() => ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["standard", "fifo"] }), NotFound));
        Ensure(put.FailedEntryCount == 0, $"PutTargets refused a queue target: {FailedTargets(put)}");

        var detail = new JsonObject
        {
            ["order"] = FidelityContext.UniqueName("o-"),
            ["qty"] = 3,
            ["price"] = 12.5,
            ["gift"] = false,
            ["note"] = null,
            ["lines"] = new JsonArray(new JsonObject { ["sku"] = "A-1" }, new JsonObject { ["sku"] = "B-2" }),
            ["text"] = "café \"quoted\"",
        };
        var sent = await ev.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = "sim2real.envelope", DetailType = "Order Placed", Detail = Dumps(detail) }],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused the event: {EntriesRepr(sent)}");
        var eventId = sent.Entries[0].EventId;

        var stdMsg = await FirstMessage(ctx, stdUrl, "standard");
        var fifoMsg = await FirstMessage(ctx, fifoUrl, "FIFO");
        var stdBody = Parse(stdMsg.Body);
        var fifoBody = Parse(fifoMsg.Body);

        Ensure(stdBody.Select(kv => kv.Key).ToHashSet().SetEquals(EnvelopeKeys), $"standard body keys were {Repr(Sorted(stdBody.Select(kv => kv.Key)))}");
        Ensure((string?)stdBody["id"] == eventId, $"delivered id {Repr(stdBody["id"])} is not the PutEvents id {Repr(eventId)}");
        Ensure(PyEqual(stdBody["detail"], detail), $"delivered detail {Repr(stdBody["detail"])} differs from {Repr(detail)}");
        var fixedFields = new JsonObject();
        foreach (var key in new[] { "version", "detail-type", "source", "account", "region", "resources" })
        {
            fixedFields[key] = stdBody[key]?.DeepClone();
        }

        var want = new JsonObject
        {
            ["version"] = "0",
            ["detail-type"] = "Order Placed",
            ["source"] = "sim2real.envelope",
            ["account"] = ctx.Account,
            ["region"] = ctx.Region,
            ["resources"] = new JsonArray(),
        };
        Ensure(PyEqual(fixedFields, want), $"envelope fields were {Repr(fixedFields)}, expected {Repr(want)}");
        Ensure(PyEqual(fifoBody, stdBody), $"the FIFO queue received a different envelope: {Repr(fifoBody)} vs standard {Repr(stdBody)}");

        var attrs = fifoMsg.Attributes ?? [];
        Ensure(attrs.GetValueOrDefault("MessageGroupId") == group, $"FIFO copy's MessageGroupId was {Repr(attrs.GetValueOrDefault("MessageGroupId"))}, expected {Repr(group)}");
        var dedup = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fifoMsg.Body)));
        Ensure(
            attrs.GetValueOrDefault("MessageDeduplicationId") == dedup,
            $"FIFO copy's MessageDeduplicationId was {Repr(attrs.GetValueOrDefault("MessageDeduplicationId"))}, expected the SHA-256 of its body {Repr(dedup)}");
        Ensure(
            stdMsg.Attributes is null || !stdMsg.Attributes.ContainsKey("MessageGroupId"),
            $"the standard copy carries a MessageGroupId: {Repr(stdMsg.Attributes?.GetValueOrDefault("MessageGroupId"))}");
    }

    /// <summary>The first message on <paramref name="url"/>, long-polled within the delivery wait.</summary>
    private static async Task<Message> FirstMessage(FidelityContext ctx, string url, string label)
    {
        var clock = FidelityTime.StartNew();
        while (clock.Elapsed.TotalSeconds < DeliveryWaitS)
        {
            var msgs = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 10,
                MessageSystemAttributeNames = ["All"],
            })).Messages ?? [];
            if (msgs.Count > 0)
            {
                return msgs[0];
            }
        }

        throw Fail($"no event reached the {label} queue within {Repr(DeliveryWaitS)}s");
    }
}
