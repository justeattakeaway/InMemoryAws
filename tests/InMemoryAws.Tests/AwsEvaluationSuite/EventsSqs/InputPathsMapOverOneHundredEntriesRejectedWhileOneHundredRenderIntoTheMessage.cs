// Translated from behavioral/events__sqs/check_input_paths_map_over_one_hundred_entries_rejected_while_one_hundred_render_into_the_message.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.input-paths-map-over-one-hundred-entries-rejected-while-one-hundred-render-into-the-message</summary>
[Category("AwsEvaluationSuite")]
public sealed class InputPathsMapOverOneHundredEntriesRejectedWhileOneHundredRenderIntoTheMessage
{
    private const string Check = "input-paths-map-over-one-hundred-entries-rejected-while-one-hundred-render-into-the-message";
    private const string Source = "sim2real.fanout";
    private const string DetailType = "path-limit";

    private static InputTransformer Transformer(int count)
    {
        var keys = Enumerable.Range(0, count).Select(i => $"p{i:000}").ToList();
        return new InputTransformer
        {
            InputPathsMap = keys.ToDictionary(k => k, k => $"$.detail.{k}"),
            InputTemplate = "{" + string.Join(", ", keys.Select(k => $"\"{k}\": \"<{k}>\"")) + "}",
        };
    }

    /// <summary>
    /// An input transformer takes at most 100 InputPathsMap entries: 101 is refused and adds no
    /// target, while 100 entries each render their own event field into the delivered message.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-transform-target-input.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.input-paths-map-over-one-hundred-entries-rejected-while-one-hundred-render-into-the-message")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;

        var bus = FidelityContext.UniqueName("sim2real-paths-bus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var queue = FidelityContext.UniqueName("sim2real-paths-q-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        var rule = FidelityContext.UniqueName("sim2real-paths-rule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source), ["detail-type"] = new JsonArray(DetailType) }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);

        var over = new Target { Id = "over", Arn = queueArn, InputTransformer = Transformer(101) };
        var got = await Refusal(
            () => events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [over] }),
            result => $"expected a refusal, but the call returned {FailedTargets(result)}");

        // The message echoes the map; its entry order is not documented, so entries compare as a set.
        const string head = "1 validation error detected: Value '{";
        const string tail = "}' at 'targets.1.member.inputTransformer.inputPathsMap' failed to satisfy " +
                            "constraint: Member must have length less than or equal to 100";
        var msg = got.Message ?? "";
        var echoed = msg.StartsWith(head, StringComparison.Ordinal) && msg.EndsWith(tail, StringComparison.Ordinal)
            ? msg[head.Length..^tail.Length].Split(", ").ToList()
            : [];
        var sentPaths = over.InputTransformer.InputPathsMap.Select(kv => $"{kv.Key}={kv.Value}").ToList();
        Ensure(
            Sorted(echoed).SequenceEqual(Sorted(sentPaths)),
            $"the refusal must echo the 101 entries sent, got {echoed.Count} entries in {Repr(msg[..Math.Min(200, msg.Length)])}");
        var expected = ("ValidationException", head + string.Join(", ", echoed) + tail);
        Ensure(got == expected, $"101 InputPathsMap entries must be refused, expected {Repr(expected)}, got {Repr(got)}");
        var left = await Targets(ctx, rule, bus);
        Ensure(left.Count == 0, $"the refused PutTargets must add no target, got {left.Count} target(s)");

        var put = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [new Target { Id = "limit", Arn = queueArn, InputTransformer = Transformer(100) }],
        });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["limit"] }), NotFound));
        Ensure(put.FailedEntryCount == 0, $"100 entries must be accepted, got {FailedTargets(put)}");
        var stored = await Targets(ctx, rule, bus);
        Ensure(
            stored.Select(t => t.InputTransformer?.InputPathsMap?.Count ?? 0).SequenceEqual([100]),
            $"the rule must hold one target with 100 paths, got {Repr(stored.Select(t => t.Id).ToList())}");

        var detail = new JsonObject();
        for (var i = 0; i < 100; i++)
        {
            detail[$"p{i:000}"] = $"v{i}-{Guid.NewGuid().ToString("N")[..8]}";
        }

        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = DetailType, Detail = Dumps(detail) }],
        });
        Ensure(sent.FailedEntryCount == 0, $"the event must be accepted, got {EntriesRepr(sent)}");

        var body = await FirstMessage(ctx, url);
        Ensure(
            EventsCaseSink.PyEqual(body, detail),
            "each of the 100 placeholders must render its own field; mismatched keys: " +
            $"{Repr(Sorted(detail.Select(kv => kv.Key).Where(k => !EventsCaseSink.PyEqual(body[k], detail[k]))).Take(10).ToList())}, body keys {body.Count}");
    }

    /// <summary>The first message to arrive on <paramref name="url"/>, its body parsed; raises when the budget runs out.</summary>
    private static async Task<JsonObject> FirstMessage(FidelityContext ctx, string url, double budgetS = 120.0)
    {
        var clock = FidelityTime.StartNew();
        while (clock.Elapsed.TotalSeconds < budgetS)
        {
            var got = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 10 })).Messages ?? [];
            foreach (var msg in got)
            {
                return Parse(msg.Body);
            }
        }

        throw Fail($"no message reached the queue within {budgetS.ToString("0.0", CultureInfo.InvariantCulture)}s");
    }
}
