// Translated from behavioral/events__sqs/check_put_events_batch_whose_every_entry_fails_still_returns_http_200.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-events-batch-whose-every-entry-fails-still-returns-http-200</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsBatchWhoseEveryEntryFailsStillReturnsHttp200
{
    private const string Label = "put-events-all-failed";

    /// <summary>
    /// PutEvents answers HTTP 200 when every entry in the batch fails, whether on a malformed
    /// Detail or a missing DetailType: each entry names its error and none is delivered.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-events-batch-whose-every-entry-fails-still-returns-http-200")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var source = FidelityContext.UniqueName("sim2real.allfail.");

        var bus = Cut(FidelityContext.UniqueName("sim2real-xsvc-allfail-"), 64);
        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Label) })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = Cut(FidelityContext.UniqueName("sim2real-xsvc-allfail-"), 80), Tags = new() { ["sim2real"] = Label } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        var rule = Cut(FidelityContext.UniqueName("sim2real-xsvc-allfail-"), 64);
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            Tags = Tags(Label),
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(source) }),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);
        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "sink", Arn = queueArn }] });
        Ensure(put.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(put)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["sink"] }), NotFound));

        // Positive control on the same wiring, re-sent until the new rule is live; the latency of
        // the delivering attempt sizes the absence window.
        FidelityStopwatch started = null!;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            started = FidelityTime.StartNew();
            var control = await events.PutEventsAsync(new PutEventsRequest
            {
                Entries = [new PutEventsRequestEntry { EventBusName = busArn, Source = source, DetailType = "probe", Detail = Dumps(new JsonObject { ["marker"] = "control" }) }],
            });
            Ensure(control.FailedEntryCount == 0, $"the control entry failed: {EntriesRepr(control)}");
            var seen = new List<string>();
            while (!seen.Contains("control") && started.Elapsed.TotalSeconds < 15)
            {
                seen.AddRange(await ReceiveMarkers(ctx, url));
            }

            if (seen.Contains("control"))
            {
                break;
            }

            Ensure(attempt < 7, "the control entry was never delivered in 8 tries");
        }

        var latency = started.Elapsed.TotalSeconds;
        while ((await ReceiveMarkers(ctx, url)).Count > 0)
        {
        }

        string[] badDetails = ["{\"marker\": \"unterminated\"", "not json at all", "{\"marker\": \"x\",}"];
        var malformed = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. badDetails.Select(d => new PutEventsRequestEntry { EventBusName = busArn, Source = source, DetailType = "probe", Detail = d })],
        });

        // Detail is valid JSON here, so an entry delivered by mistake would surface its marker.
        var untyped = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. new[] { "untyped-1", "untyped-2" }.Select(m => new PutEventsRequestEntry { EventBusName = busArn, Source = source, Detail = Dumps(new JsonObject { ["marker"] = m }) })],
        });
        var expectedErrors = new Dictionary<string, (string, string)>
        {
            ["malformed"] = ("MalformedDetail", "Detail is malformed."),
            ["untyped"] = ("InvalidArgument", "Parameter DetailType is not valid. Reason: DetailType is a required argument."),
        };
        foreach (var (label, resp, sent) in new[] { ("malformed", malformed, badDetails.Length), ("untyped", untyped, 2) })
        {
            Ensure(resp.HttpStatusCode == HttpStatusCode.OK, $"the all-{label} batch answered HTTP {(int)resp.HttpStatusCode}, expected 200");
            Ensure(resp.FailedEntryCount == sent, $"the all-{label} batch reported FailedEntryCount {Repr(resp.FailedEntryCount)}, expected {sent}");
            Ensure(resp.Entries.Count == sent, $"the all-{label} batch returned {resp.Entries.Count} results for {sent} entries");
            for (var i = 0; i < resp.Entries.Count; i++)
            {
                var entry = resp.Entries[i];
                Ensure((entry.ErrorCode, entry.ErrorMessage) == expectedErrors[label], $"all-{label} entry {i} result was {Repr(EntryRepr(entry))}");
                Ensure(entry.EventId is null, $"failed {label} entry {i} carried an EventId: {Repr(EntryRepr(entry))}");
            }
        }

        // The rule matches the source of every failed entry, so any delivery would land here.
        var window = FidelityTime.StartNew();
        var late = new List<string>();
        while (window.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            late.AddRange(await ReceiveMarkers(ctx, url));
        }

        Ensure(late.Count == 0, $"failed entries were delivered anyway: {Repr(late)}");

        var after = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = busArn, Source = source, DetailType = "probe", Detail = Dumps(new JsonObject { ["marker"] = "after" }) }],
        });
        Ensure(after.FailedEntryCount == 0, $"the closing control failed: {EntriesRepr(after)}");
        var tail = new List<string>();
        var end = FidelityTime.StartNew();
        while (!tail.Contains("after"))
        {
            Ensure(end.Elapsed.TotalSeconds < 120, $"the closing control never arrived; saw {Repr(tail)}");
            tail.AddRange(await ReceiveMarkers(ctx, url));
        }

        Ensure(tail.SequenceEqual(["after"]), $"the queue received {Repr(tail)}, expected only the closing control");
    }

    private static string Cut(string s, int length) => s.Length <= length ? s : s[..length];

    private static async Task<List<string>> ReceiveMarkers(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        var output = new List<string>();
        foreach (var m in got.Messages ?? [])
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            output.Add(JsonNode.Parse(m.Body)!["detail"]?["marker"]?.GetValue<string>() ?? "?");
        }

        return output;
    }
}
