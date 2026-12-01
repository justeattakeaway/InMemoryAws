// Translated from behavioral/events__sqs/check_target_input_path_over_256_characters_rejected_while_at_limit_path_delivers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.target-input-path-over-256-characters-rejected-while-at-limit-path-delivers</summary>
[Category("AwsEvaluationSuite")]
public sealed class TargetInputPathOver256CharactersRejectedWhileAtLimitPathDelivers
{
    private const string Check = "target-input-path-over-256-characters-rejected-while-at-limit-path-delivers";
    private const string TargetId = "path-probe";
    private const string Prefix = "$.detail.";

    // The detail key whose JSONPath is exactly 256 characters, and a one-letter-longer sibling.
    private static readonly string Key = new('k', 256 - Prefix.Length);
    private static readonly string LongKey = Key + "k";

    /// <summary>
    /// A target InputPath of exactly 256 characters delivers only the value it selects, while a
    /// 257-character path is refused and the stored target keeps delivering through its old path.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.target-input-path-over-256-characters-rejected-while-at-limit-path-delivers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName("sim2real-inpath-bus-");
        var rule = FidelityContext.UniqueName("sim2real-inpath-rule-");
        var source = $"sim2real.{rule}";

        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-inpath-q-"), Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = queueUrl }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(source) }),
            State = RuleState.DISABLED,
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, queueUrl, queueArn, ruleArn);

        var atLimit = Prefix + Key;
        var overLimit = Prefix + LongKey;
        Ensure((atLimit.Length, overLimit.Length) == (256, 257), $"path lengths are {atLimit.Length} and {overLimit.Length}");

        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = TargetId, Arn = queueArn, InputPath = atLimit }] });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = [TargetId] }), NotFound));
        Ensure(put.FailedEntryCount == 0, $"the 256-character InputPath failed: {FailedTargets(put)}");
        await events.EnableRuleAsync(new EnableRuleRequest { Name = rule, EventBusName = bus });

        var (_, body) = await AwaitMarker(ctx, queueUrl, bus, source, resend: true);
        Ensure(body.Count == 1 && body.ContainsKey("marker"), $"the delivered body has keys {Repr(Sorted(body.Select(kv => kv.Key)))}");

        var got = await Refusal(
            () => events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = TargetId, Arn = queueArn, InputPath = overLimit }] }),
            result => $"expected the call to be refused, but it succeeded: {FailedTargets(result)}");
        Ensure(
            got == ("ValidationException",
                $"1 validation error detected: Value '{overLimit}' at 'targets.1.member.inputPath' " +
                "failed to satisfy constraint: Member must have length less than or equal to 256"),
            $"a 257-character InputPath gave {Repr(got)}");

        var stored = (await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? [];
        Ensure(
            stored.Select(t => (t.Id, t.InputPath)).SequenceEqual([(TargetId, atLimit)]),
            $"after the refused update the rule lists {stored.Count} target(s) with InputPath lengths {Repr(stored.Select(t => (t.InputPath ?? "").Length).ToList())}, expected one of 256");

        // Routing is already live, so one event must arrive through the unchanged 256-character path.
        var (_, again) = await AwaitMarker(ctx, queueUrl, bus, source, resend: false);
        Ensure(again.Count == 1 && again.ContainsKey("marker"), $"the second delivered body has keys {Repr(Sorted(again.Select(kv => kv.Key)))}");
    }

    private static async Task Send(AmazonEventBridgeClient events, string bus, string source, string marker)
    {
        var detail = new JsonObject
        {
            [Key] = new JsonObject { ["marker"] = marker },
            [LongKey] = new JsonObject { ["marker"] = "wrong-key" },
            ["other"] = 1,
        };
        var resp = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = "path-probe", Detail = Dumps(detail) }],
        });
        Ensure(resp.FailedEntryCount == 0, $"PutEvents reported a failed entry: {EntriesRepr(resp)}");
    }

    private static async Task<List<JsonObject>> Drain(FidelityContext ctx, string queueUrl)
    {
        var sqs = ctx.Sqs;
        var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
        foreach (var m in msgs)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = queueUrl, ReceiptHandle = m.ReceiptHandle });
        }

        return [.. msgs.Select(m => Parse(m.Body))];
    }

    /// <summary>The body that carried a fresh marker, re-sending while a new rule's routing goes live.</summary>
    private static async Task<(string Marker, JsonObject Body)> AwaitMarker(FidelityContext ctx, string queueUrl, string bus, string source, bool resend, double budgetS = 120.0)
    {
        var clock = FidelityTime.StartNew();
        var seen = new List<JsonObject>();
        var marker = Guid.NewGuid().ToString("N");
        await Send(ctx.Events, bus, source, marker);
        var sent = 1;
        while (true)
        {
            foreach (var body in await Drain(ctx, queueUrl))
            {
                if (PyEqual(body, new JsonObject { ["marker"] = marker }))
                {
                    return (marker, body);
                }

                seen.Add(body);
            }

            if (clock.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"no delivery carried marker after {sent} event(s); other bodies: {Repr(seen.Take(3).ToList())}");
            }

            if (resend && sent < 12)
            {
                marker = Guid.NewGuid().ToString("N");
                await Send(ctx.Events, bus, source, marker);
                sent++;
            }
        }
    }
}
