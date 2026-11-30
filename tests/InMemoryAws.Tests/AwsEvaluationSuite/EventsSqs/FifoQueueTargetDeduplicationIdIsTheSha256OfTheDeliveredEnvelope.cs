// Translated from behavioral/events__sqs/check_fifo_queue_target_deduplication_id_is_the_sha256_of_the_delivered_envelope.py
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

/// <summary>events__sqs.fifo-queue-target-deduplication-id-is-the-sha256-of-the-delivered-envelope</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoQueueTargetDeduplicationIdIsTheSha256OfTheDeliveredEnvelope
{
    private const string Check = "fifo-queue-target-deduplication-id-is-the-sha256-of-the-delivered-envelope";
    private const string Source = "sim2real.fifo-dedup";
    private const string GroupId = "ledger-7";

    /// <summary>
    /// A rule delivering to a FIFO queue with content-based deduplication sends each event under its
    /// group id with the SHA-256 of the delivered body as its deduplication id, so two events with an
    /// identical detail both arrive.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.fifo-queue-target-deduplication-id-is-the-sha256-of-the-delivered-envelope")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName("sim2real-fifodd-bus-");
        var rule = FidelityContext.UniqueName("sim2real-fifodd-rule-");
        var queue = FidelityContext.UniqueName("sim2real-fifodd-q-") + ".fifo";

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

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queue,
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        await AllowEventBridge(ctx, url, queueArn, ruleArn);

        var put = await ev.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [new Target { Id = "fifo", Arn = queueArn, SqsParameters = new SqsParameters { MessageGroupId = GroupId } }],
        });
        Ensure(put.FailedEntryCount == 0, $"PutTargets failed entries: {Repr(put.FailedEntryCount)}");
        ctx.OnCleanup(Teardown(() => ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["fifo"] }), NotFound));

        var detail = Dumps(new JsonObject { ["invoice"] = "inv-118", ["amount"] = 42 });
        var sent = new HashSet<string>();
        var received = new Dictionary<string, (string Body, Dictionary<string, string> Attrs)>();
        HashSet<string> pair = [];

        // A rule or target this new may not match yet, so a fresh identical pair is sent until both
        // events of one pair arrive.
        for (var i = 0; i < 8; i++)
        {
            var resp = await ev.PutEventsAsync(new PutEventsRequest
            {
                Entries =
                [
                    new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = "invoice.issued", Detail = detail },
                    new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = "invoice.issued", Detail = detail },
                ],
            });
            Ensure(resp.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(resp)}");
            pair = [.. resp.Entries.Select(e => e.EventId)];
            sent.UnionWith(pair);
            foreach (var (id, got) in await DrainIds(ctx, url, pair, 20.0))
            {
                received[id] = got;
            }

            if (pair.IsSubsetOf(received.Keys))
            {
                break;
            }
        }

        Ensure(pair.IsSubsetOf(received.Keys), $"no identical pair was delivered whole; {received.Count} of {sent.Count} event(s) arrived");
        Ensure(received.Keys.All(sent.Contains), $"{received.Keys.Count(k => !sent.Contains(k))} message(s) arrived that no PutEvents sent");

        var dedupIds = new HashSet<string>();
        foreach (var (_, (body, attrs)) in received)
        {
            var envelope = JsonNode.Parse(body)!;
            Ensure(PyEqual(envelope["detail"], JsonNode.Parse(detail)), $"delivered detail {Repr(envelope["detail"])}");
            Ensure(attrs.GetValueOrDefault("MessageGroupId") == GroupId, $"MessageGroupId {Repr(attrs.GetValueOrDefault("MessageGroupId"))}, expected {Repr(GroupId)}");
            var want = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
            Ensure(
                attrs.GetValueOrDefault("MessageDeduplicationId") == want,
                $"MessageDeduplicationId {Repr(attrs.GetValueOrDefault("MessageDeduplicationId"))} is not the SHA-256 {Repr(want)} of the delivered body");
            dedupIds.Add(attrs["MessageDeduplicationId"]);
        }

        Ensure(dedupIds.Count == received.Count, $"{received.Count} delivered events share {dedupIds.Count} deduplication id(s)");
    }

    /// <summary>Receive until every event id in <paramref name="want"/> arrived or <paramref name="budgetS"/> passed; map id -> (body, attrs).</summary>
    private static async Task<Dictionary<string, (string, Dictionary<string, string>)>> DrainIds(FidelityContext ctx, string url, HashSet<string> want, double budgetS)
    {
        var sqs = ctx.Sqs;
        var got = new Dictionary<string, (string, Dictionary<string, string>)>();
        var clock = FidelityTime.StartNew();
        while (!want.IsSubsetOf(got.Keys) && clock.Elapsed.TotalSeconds < budgetS)
        {
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url,
                MaxNumberOfMessages = 10,
                WaitTimeSeconds = 5,
                MessageSystemAttributeNames = ["MessageDeduplicationId", "MessageGroupId"],
            });
            foreach (var msg in resp.Messages ?? [])
            {
                var eventId = JsonNode.Parse(msg.Body)!["id"]!.GetValue<string>();
                got[eventId] = (msg.Body, msg.Attributes ?? []);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        return got;
    }
}
