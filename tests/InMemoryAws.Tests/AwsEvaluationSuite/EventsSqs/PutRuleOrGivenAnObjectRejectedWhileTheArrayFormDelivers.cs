// Translated from behavioral/events__sqs/check_put_rule_or_given_an_object_rejected_while_the_array_form_delivers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-rule-or-given-an-object-rejected-while-the-array-form-delivers</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutRuleOrGivenAnObjectRejectedWhileTheArrayFormDelivers
{
    private const string Check = "put-rule-or-given-an-object-rejected-while-the-array-form-delivers";
    private const string Reason = "It must be an Array followed with $or.";
    private const string TierBranch = """{"detail": {"tier": ["gold"]}}""";
    private const string RegionBranch = """{"detail": {"region-code": ["eu"]}}""";

    /// <summary>
    /// PutRule refuses a pattern whose `$or` is an object rather than an array and stores no rule;
    /// the same branches given as an array are stored and deliver an event matching one branch.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-rule-or-given-an-object-rejected-while-the-array-form-delivers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName("sim2real.orob.");
        var (bus, _) = await NewBus(ctx, "sim2real-orob-bus-", Check);

        var bad = FidelityContext.UniqueName("sim2real-orob-obj-");
        var badPattern = Pattern(source, new JsonObject { ["a"] = JsonNode.Parse(TierBranch), ["b"] = JsonNode.Parse(RegionBranch) });

        // Registered before the call so a rule wrongly accepted is still removed.
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = bad, EventBusName = bus }), NotFound));
        var got = await Refused(() => events.PutRuleAsync(new PutRuleRequest
        {
            Name = bad, EventBusName = bus, EventPattern = badPattern, State = RuleState.ENABLED, Tags = Tags(Check),
        }));

        // The parser reports the column just past the brace that opens the $or object.
        var column = badPattern.IndexOf("\"$or\": {", StringComparison.Ordinal) + "\"$or\": ".Length + 2;
        var expected = PatternRefusal(badPattern, Reason, column);
        Ensure(got == expected, $"PutRule with an object $or answered {Repr(got)}, not {Repr(expected)}");
        var missing = await Refused(() => events.DescribeRuleAsync(new DescribeRuleRequest { Name = bad, EventBusName = bus }));
        Ensure(
            missing == ("ResourceNotFoundException", $"Rule {bad} does not exist on EventBus {bus}."),
            $"after the refusal DescribeRule answered {Repr(missing)}");

        var queue = await NewQueue(ctx, "sim2real-orob-q-", Check);
        EnsureQueueShape(ctx, queue);

        var goodPattern = Pattern(source, new JsonArray(JsonNode.Parse(TierBranch), JsonNode.Parse(RegionBranch)));
        var (good, ruleArn) = await NewRule(ctx, bus, "sim2real-orob-arr-", goodPattern, Check, state: RuleState.ENABLED);
        EnsureRuleArnShape(ctx, bus, good, ruleArn);
        var stored = await ReadRule(ctx, good, bus);
        Ensure(
            JsonNode.DeepEquals(Parse(stored.EventPattern), Parse(goodPattern)),
            $"the array-form rule reads back as {Repr(stored.EventPattern)}");
        await Point(ctx, bus, good, ruleArn, queue, "q", "PutTargets refused the queue");

        var marker = FidelityContext.UniqueName("ord-");
        var sent = await Put(ctx, new PutEventsRequestEntry
        {
            EventBusName = bus,
            Source = source,
            DetailType = "Order",
            Detail = Dumps(new JsonObject { ["order"] = marker, ["tier"] = "silver", ["region-code"] = "eu" }),
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused the entry: {EntriesRepr(sent)}");

        var budget = Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 90.0));
        var clock = FidelityTime.StartNew();
        var orders = new HashSet<string>();
        while (!orders.Contains(marker))
        {
            Ensure(
                clock.Elapsed.TotalSeconds < budget,
                $"the array-form $or rule delivered no event matching its second branch; got {Repr(orders)}");
            foreach (var body in await Pull(ctx, queue.Url, 2, visibilityTimeout: 120))
            {
                orders.Add(DetailText(body, "order"));
                Ensure((string?)body["source"] == source, $"the queue received an event from {Repr(body["source"])}");
            }
        }
    }

    private static string Pattern(string source, JsonNode or) => Dumps(new JsonObject { ["source"] = new JsonArray(source), ["$or"] = or });

    private static Task<(string? Code, string? Message)> Refused<T>(Func<Task<T>> call)
        where T : class =>
        Refusal(call, answer => $"the call was expected to be refused but returned {answer}");
}
