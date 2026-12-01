// Translated from behavioral/events__sqs/check_deleted_rule_stops_delivering_while_a_sibling_rule_on_the_same_pattern_keeps_delivering.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.deleted-rule-stops-delivering-while-a-sibling-rule-on-the-same-pattern-keeps-delivering</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletedRuleStopsDeliveringWhileASiblingRuleOnTheSamePatternKeepsDelivering
{
    private const string Check = "deleted-rule-stops-delivering-while-a-sibling-rule-on-the-same-pattern-keeps-delivering";
    private const string Source = "sim2real.rule-removal";
    private const string DetailType = "OrderPlaced";
    private const double QuietS = 30.0;
    private const double HoldS = 10.0;

    /// <summary>
    /// Once a rule is deleted its queue receives no further events, while a sibling rule with the
    /// same pattern on the same bus still delivers each event, and the deleted rule reads as not found.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.deleted-rule-stops-delivering-while-a-sibling-rule-on-the-same-pattern-keeps-delivering")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "its quiet window needs 40 s, but the check gives it only max(time_left() - 60, time_left() / 2) seconds, about 29 under the runner's 60-second emulator budget, so it gives up as not graded")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;

        var bus = FidelityContext.UniqueName("sim2real-behav-rmbus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check[..Math.Min(200, Check.Length)]) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var pattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source), ["detail-type"] = new JsonArray(DetailType) });
        var wiring = new Dictionary<string, (string Rule, string Url)>();
        foreach (var label in new[] { "doomed", "kept" })
        {
            var rule = FidelityContext.UniqueName($"sim2real-behav-{label}-");
            var ruleArn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = pattern })).RuleArn;
            ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus, Force = true }), NotFound));
            var queue = FidelityContext.UniqueName($"sim2real-behav-{label}-q-");
            var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = "rule-removal" } })).QueueUrl;
            ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
            var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
            await AllowEventBridge(ctx, url, queueArn, ruleArn);
            var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "queue", Arn = queueArn }] });
            ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["queue"] }), NotFound));
            Ensure(put.FailedEntryCount == 0, $"PutTargets refused {label}: {FailedTargets(put)}");
            wiring[label] = (rule, url);
        }

        var (doomedRule, doomedUrl) = wiring["doomed"];
        var (keptRule, keptUrl) = wiring["kept"];

        // Positive control: both rules deliver. A just-created rule may miss its first event, so a
        // fresh marker is sent every 10 s until both queues hold one.
        var seenDoomed = new HashSet<string?>();
        var seenKept = new HashSet<string?>();
        var sent = new List<string>();
        var timeoutS = BudgetSeconds(ctx, 120.0);
        var clock = FidelityTime.StartNew();
        var deadline = clock.Elapsed.TotalSeconds + timeoutS;
        var lastSend = -1e9;
        while (!seenDoomed.Overlaps(seenKept))
        {
            if (clock.Elapsed.TotalSeconds - lastSend >= 10.0)
            {
                sent.Add($"before-{sent.Count}");
                await Put(events, bus, sent[^1]);
                lastSend = clock.Elapsed.TotalSeconds;
            }

            seenDoomed.UnionWith(await Drain(ctx, doomedUrl));
            seenKept.UnionWith(await Drain(ctx, keptUrl));
            var expired = clock.Elapsed.TotalSeconds >= deadline;
            if (expired && timeoutS < 120.0)
            {
                throw new TimeoutException("positive control: both rules must deliver the same event: the run budget ended first; not graded");
            }

            Ensure(
                !expired,
                $"positive control: markers {Repr(sent)} reached doomed={Repr(Sorted(seenDoomed.Select(m => m ?? "")))} " +
                $"kept={Repr(Sorted(seenKept.Select(m => m ?? "")))}; both rules must deliver the same event");
        }

        await events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = doomedRule, EventBusName = bus, Ids = ["queue"] });
        await events.DeleteRuleAsync(new DeleteRuleRequest { Name = doomedRule, EventBusName = bus });

        var (code, message) = await Refusal(() => events.DescribeRuleAsync(new DescribeRuleRequest { Name = doomedRule, EventBusName = bus }));
        var got = (code, (message ?? "").Replace(doomedRule, "<rule>", StringComparison.Ordinal).Replace(bus, "<bus>", StringComparison.Ordinal));
        var want = ("ResourceNotFoundException", "Rule <rule> does not exist on EventBus <bus>.");
        Ensure(got == want, $"DescribeRule on the deleted rule: expected {Repr(want)}, got {Repr(got)}");

        var listTimeoutS = BudgetSeconds(ctx, 30.0);
        var listDeadline = clock.Elapsed.TotalSeconds + listTimeoutS;
        List<string> listed;
        while (true)
        {
            listed = await ListRuleNames(events, bus);
            if (listed.SequenceEqual([keptRule]) || clock.Elapsed.TotalSeconds > listDeadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        if (!listed.SequenceEqual([keptRule]) && listTimeoutS < 30.0)
        {
            throw new TimeoutException("ListRules on the bus must hold only the surviving rule: the run budget ended first; not graded");
        }

        Ensure(
            listed.SequenceEqual([keptRule]),
            $"ListRules on the bus must hold only the surviving rule, got {listed.Count} names " +
            $"(surviving rule present: {Repr(listed.Contains(keptRule))}, deleted rule present: {Repr(listed.Contains(doomedRule))})");

        // Rule deletion reaches event routing eventually, not at once, and until it has, an event may
        // still reach the deleted rule's queue. A fresh event is sent every 5 s until, over a fixed
        // quiet window, every event sent reached the surviving rule's queue and none the deleted
        // rule's, watched a fixed hold past the newest; an event reaching it restarts the window.
        var sentAt = new Dictionary<string, double>();
        var keptSeen = new HashSet<string?>();
        var leaks = new List<string>();
        var quietFrom = clock.Elapsed.TotalSeconds;
        lastSend = -1e9;
        timeoutS = BudgetSeconds(ctx, 300.0);
        deadline = clock.Elapsed.TotalSeconds + timeoutS;
        while (true)
        {
            var now = clock.Elapsed.TotalSeconds;
            if (now - quietFrom < QuietS && now - lastSend >= 5.0)
            {
                var marker = $"after-delete-{sentAt.Count}";
                await Put(events, bus, marker);
                sentAt[marker] = lastSend = now;
            }

            keptSeen.UnionWith(await Drain(ctx, keptUrl));
            foreach (var marker in await Drain(ctx, doomedUrl))
            {
                if (marker is not null && sentAt.TryGetValue(marker, out var at) && at >= quietFrom)
                {
                    leaks.Add(marker);
                    quietFrom = clock.Elapsed.TotalSeconds;
                }
            }

            var window = sentAt.Where(kv => kv.Value >= quietFrom).Select(kv => kv.Key).ToList();
            if (now - quietFrom >= QuietS + HoldS && window.Count > 0 && window.All(keptSeen.Contains))
            {
                break;
            }

            var expired = clock.Elapsed.TotalSeconds >= deadline;
            if (expired && timeoutS < 300.0)
            {
                throw new TimeoutException(
                    $"no {QuietS.ToString("0", CultureInfo.InvariantCulture)} s window passed in which the deleted rule's queue received " +
                    "none of the fresh events: the run budget ended first; not graded");
            }

            Ensure(
                !expired,
                $"no {QuietS.ToString("0", CultureInfo.InvariantCulture)} s window passed in which the deleted rule's queue received none of " +
                $"the fresh events and the surviving rule's queue received each; it received {Repr(leaks)}, " +
                $"the surviving queue is missing {Repr(Sorted(window.Where(m => !keptSeen.Contains(m))))}");
        }
    }

    /// <summary><paramref name="wanted"/> seconds, cut to the time left minus a cleanup margin, never under half of it.</summary>
    private static double BudgetSeconds(FidelityContext ctx, double wanted)
    {
        var left = ctx.TimeLeftSeconds;
        return Math.Max(1.0, Math.Min(wanted, Math.Max(left - 60.0, left / 2)));
    }

    /// <summary>Receive and delete what the queue holds now; return the <c>detail.marker</c> of each event.</summary>
    private static async Task<List<string?>> Drain(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        var markers = new List<string?>();
        foreach (var msg in resp.Messages ?? [])
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            markers.Add(JsonNode.Parse(msg.Body)?["detail"]?["marker"]?.GetValue<string>());
        }

        return markers;
    }

    private static async Task Put(AmazonEventBridgeClient events, string bus, string marker)
    {
        var resp = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = DetailType, Detail = Dumps(new JsonObject { ["marker"] = marker }) }],
        });
        Ensure(resp.FailedEntryCount == 0, $"PutEvents refused the entry: {EntriesRepr(resp)}");
    }

    private static async Task<List<string>> ListRuleNames(AmazonEventBridgeClient events, string bus)
    {
        var names = new List<string>();
        string? token = null;
        do
        {
            var page = await events.ListRulesAsync(new ListRulesRequest { EventBusName = bus, NamePrefix = "sim2real-behav-", NextToken = token });
            names.AddRange((page.Rules ?? []).Select(r => r.Name));
            token = page.NextToken;
        }
        while (!string.IsNullOrEmpty(token));

        return names;
    }
}
