// Translated from behavioral/events__sqs/check_events_prefix_on_the_stamped_region_withholds_events_when_the_operand_does_not_lead_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-prefix-on-the-stamped-region-withholds-events-when-the-operand-does-not-lead-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsPrefixOnTheStampedRegionWithholdsEventsWhenTheOperandDoesNotLeadIt
{
    private const string Check = "events-prefix-on-the-stamped-region-withholds-events-when-the-operand-does-not-lead-it";
    private const string DetailType = "Region Probe";

    // The put event's detail carries its own "region" key, which the envelope matcher must ignore.
    private const string DetailRegion = "zz-north-1";
    private const string ControlType = "Region Probe Control";

    /// <summary>
    /// A prefix on the region EventBridge stamps on the envelope withholds the event when the operand
    /// sits inside the region, differs in case, runs past its end or fits only the detail's own "region",
    /// while each such rule delivers its control event and the region's true leading characters deliver it.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-prefix-on-the-stamped-region-withholds-events-when-the-operand-does-not-lead-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName("sim2real-xsvc-src-");
        var bus = FidelityContext.UniqueName("sim2real-xsvc-bus-");
        var region = ctx.Region;
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var withheldOperands = new (string Label, string Operand)[]
        {
            ("inside", region[1..5]),
            ("upper-case", region[..3].ToUpperInvariant()),
            ("past-the-end", $"{region}.0"),
            ("detail-only", DetailRegion[..3]),
        };

        // Each withholding rule also admits the control detail-type, so its own queue shows it is live.
        var withheld = new Dictionary<string, string>();
        foreach (var (label, operand) in withheldOperands)
        {
            withheld[label] = await Wire(ctx, bus, new JsonObject
            {
                ["source"] = new JsonArray(source),
                ["$or"] = new JsonArray(
                    new JsonObject { ["region"] = new JsonArray(new JsonObject { ["prefix"] = operand }) },
                    new JsonObject { ["detail-type"] = new JsonArray(ControlType) }),
            });
        }

        var leading = await Wire(ctx, bus, new JsonObject
        {
            ["source"] = new JsonArray(source),
            ["region"] = new JsonArray(new JsonObject { ["prefix"] = region[..3] }),
        });
        var detail = Dumps(new JsonObject { ["region"] = DetailRegion });
        var probe = new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = DetailType, Detail = detail };
        var control = new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = ControlType, Detail = detail };
        var queues = new Dictionary<string, string>(withheld) { ["leading"] = leading };
        var got = queues.Keys.ToDictionary(label => label, _ => new List<JsonNode>());

        // Every withholding queue holds a control event and the leading queue holds the probe.
        bool Ready() =>
            withheld.Keys.All(label => got[label].Any(e => KindOf(e) == ControlType))
            && got["leading"].Any(e => KindOf(e) == DetailType);

        var sends = 0;
        var clock = FidelityTime.StartNew();
        var sent = 0.0;
        var cutoff = clock.Elapsed.TotalSeconds + 180;

        // Re-send (five times at most) while a newly created rule has not started matching.
        while (!Ready())
        {
            if (sends < 5 && (sends == 0 || clock.Elapsed.TotalSeconds - sent > 30))
            {
                var put = await events.PutEventsAsync(new PutEventsRequest { Entries = [probe, control] });
                Ensure(put.FailedEntryCount == 0, $"PutEvents refused an entry: {EntriesRepr(put)}");
                sends++;
                sent = clock.Elapsed.TotalSeconds;
            }

            foreach (var (label, url) in queues)
            {
                got[label].AddRange(await Fetch(ctx, url));
            }

            if (clock.Elapsed.TotalSeconds > cutoff)
            {
                var seen = got.ToDictionary(kv => kv.Key, kv => Sorted(kv.Value.Select(e => KindOf(e) ?? "").Distinct()));
                throw Fail($"after {sends} sends the queues held only {Repr(seen)}");
            }
        }

        var latency = clock.Elapsed.TotalSeconds - sent;
        var env = got["leading"].First(e => KindOf(e) == DetailType);
        var stamped = (env["region"]?.GetValue<string>(), env["account"]?.GetValue<string>(), env["source"]?.GetValue<string>());
        Ensure(
            stamped == (region, ctx.Account, source),
            $"the delivered envelope carries region/source {Repr(env["region"])}/{Repr(env["source"])}");
        Ensure(
            EventsCaseSink.PyEqual(env["detail"], new JsonObject { ["region"] = DetailRegion }),
            $"the detail changed in transit: {Repr(env["detail"])}");

        // Every withholding rule is proven live; watch its queue for three times the latency more.
        var stop = clock.Elapsed.TotalSeconds + Math.Max(10.0, 3 * latency);
        while (clock.Elapsed.TotalSeconds < stop)
        {
            foreach (var (label, url) in withheld)
            {
                got[label].AddRange(await Fetch(ctx, url));
            }
        }

        var leaks = withheld.Keys.ToDictionary(label => label, label => got[label].Count(e => KindOf(e) == DetailType));
        Ensure(
            leaks.Values.All(n => n == 0),
            $"prefix rules whose operand does not lead {Repr(region)} delivered the probe: {Repr(leaks)}");
    }

    private static string? KindOf(JsonNode e) => e["detail-type"]?.GetValue<string>();

    /// <summary>A single short receive; deletes and returns the envelopes in it.</summary>
    private static async Task<List<JsonNode>> Fetch(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var page = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        var envs = new List<JsonNode>();
        foreach (var msg in page.Messages ?? [])
        {
            envs.Add(JsonNode.Parse(msg.Body)!);
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
        }

        return envs;
    }

    /// <summary>A tagged queue fed by its own rule on <paramref name="bus"/>; returns the queue URL, all teardowns registered.</summary>
    private static async Task<string> Wire(FidelityContext ctx, string bus, JsonObject pattern)
    {
        var (events, sqs) = (ctx.Events, ctx.Sqs);
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-xsvc-q-"), Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        var rule = FidelityContext.UniqueName("sim2real-xsvc-rule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = Dumps(pattern), Tags = Tags(Check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, arn, ruleArn);
        var added = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "q", Arn = arn }] });
        Ensure(added.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(added)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["q"] }), NotFound));
        return url;
    }
}
