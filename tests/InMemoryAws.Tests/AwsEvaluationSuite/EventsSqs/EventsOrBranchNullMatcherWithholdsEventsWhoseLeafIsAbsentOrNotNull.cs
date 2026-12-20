// Translated from behavioral/events__sqs/check_events_or_branch_null_matcher_withholds_events_whose_leaf_is_absent_or_not_null.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-or-branch-null-matcher-withholds-events-whose-leaf-is-absent-or-not-null</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsOrBranchNullMatcherWithholdsEventsWhoseLeafIsAbsentOrNotNull
{
    private const string Check = "events-or-branch-null-matcher-withholds-events-whose-leaf-is-absent-or-not-null";
    private const string DetailType = "Cart Checked Out";

    // One $or branch asks for a null coupon, the other for the gold tier.
    private const string Or = """[{"detail": {"coupon": [null]}}, {"detail": {"tier": ["gold"]}}]""";

    private static readonly (string Label, string Body)[] Details =
    [
        ("coupon-null", """{"coupon": null, "tier": "silver"}"""),
        ("tier-gold", """{"tier": "gold"}"""),
        ("coupon-absent", """{"tier": "silver"}"""),
        ("coupon-string-null", """{"coupon": "null", "tier": "silver"}"""),
        ("coupon-empty-object", """{"coupon": {}, "tier": "silver"}"""),
        ("coupon-false", """{"coupon": false, "tier": "silver"}"""),
        ("coupon-empty-string", """{"coupon": "", "tier": "silver"}"""),
    ];

    private static readonly HashSet<string> Delivered = ["coupon-null", "tier-gold"];

    /// <summary>
    /// A null matcher inside one $or branch withholds events whose leaf is absent, "null", {}, false or ""
    /// when no other branch matches, while the null leaf and the other branch each still deliver.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-or-branch-null-matcher-withholds-events-whose-leaf-is-absent-or-not-null")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var (events, sqs) = (ctx.Events, ctx.Sqs);
        var source = FidelityContext.UniqueName("sim2real-xsvc-src-");
        var bus = FidelityContext.UniqueName("sim2real-xsvc-bus-");
        var rule = FidelityContext.UniqueName("sim2real-xsvc-rule-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-xsvc-q-"), Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        var pattern = new JsonObject { ["source"] = new JsonArray(source), ["detail-type"] = new JsonArray(DetailType), ["$or"] = JsonNode.Parse(Or) };
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = Dumps(pattern), Tags = Tags(Check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, arn, ruleArn);
        var added = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "cart", Arn = arn }] });
        Ensure(added.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(added)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["cart"] }), NotFound));
        var batch = Details.Select(d => new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = DetailType, Detail = Dumps(Detail(d.Label)) }).ToList();

        var arrived = new Dictionary<string, JsonNode>();
        var rounds = 0;
        var clock = FidelityTime.StartNew();
        var sentAt = 0.0;
        var giveUp = clock.Elapsed.TotalSeconds + 180;

        // Re-send the whole batch, at most five times, while the new rule is not yet matching.
        while (!Delivered.IsSubsetOf(arrived.Keys))
        {
            if (rounds < 5 && (rounds == 0 || clock.Elapsed.TotalSeconds - sentAt > 30))
            {
                var res = await events.PutEventsAsync(new PutEventsRequest { Entries = batch });
                Ensure(res.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(res)}");
                rounds++;
                sentAt = clock.Elapsed.TotalSeconds;
            }

            foreach (var body in await Pull(ctx, url))
            {
                arrived[body["detail"]!["label"]!.GetValue<string>()] = body;
            }

            if (clock.Elapsed.TotalSeconds > giveUp)
            {
                throw Fail($"the delivering events never all arrived: got {Repr(Sorted(arrived.Keys))}");
            }
        }

        var latency = clock.Elapsed.TotalSeconds - sentAt;

        // Keep reading for three times the delivery latency the controls showed, so a late event the
        // pattern should withhold still shows up here.
        var stop = clock.Elapsed.TotalSeconds + Math.Max(10.0, 3 * latency);
        while (clock.Elapsed.TotalSeconds < stop)
        {
            foreach (var body in await Pull(ctx, url))
            {
                arrived[body["detail"]!["label"]!.GetValue<string>()] = body;
            }
        }

        var leaked = Sorted(arrived.Keys.Except(Delivered));
        Ensure(leaked.Count == 0, $"events matching neither $or branch were delivered: {Repr(leaked)}");
        Ensure(arrived.Keys.ToHashSet().SetEquals(Delivered), $"delivered {Repr(Sorted(arrived.Keys))}, expected {Repr(Sorted(Delivered))}");
        Ensure(
            EventsCaseSink.PyEqual(arrived["coupon-null"]["detail"], Detail("coupon-null")),
            $"the null coupon was not delivered intact: {Repr(arrived["coupon-null"]["detail"])}");
    }

    /// <summary><c>{"label": label, **_DETAILS[label]}</c>.</summary>
    private static JsonObject Detail(string label)
    {
        var detail = new JsonObject { ["label"] = label };
        foreach (var (key, value) in Parse(Details.First(d => d.Label == label).Body))
        {
            detail[key] = value?.DeepClone();
        }

        return detail;
    }

    /// <summary>Read and delete up to ten messages in one short poll, returning their event bodies.</summary>
    private static async Task<List<JsonNode>> Pull(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
        var bodies = new List<JsonNode>();
        foreach (var m in resp.Messages ?? [])
        {
            bodies.Add(JsonNode.Parse(m.Body)!);
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return bodies;
    }
}
