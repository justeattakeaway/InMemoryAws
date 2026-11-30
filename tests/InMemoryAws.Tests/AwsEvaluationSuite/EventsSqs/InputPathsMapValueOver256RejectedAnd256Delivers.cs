// Translated from behavioral/events__sqs/check_input_paths_map_value_over_256_rejected_and_256_delivers.py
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

/// <summary>events__sqs.input-paths-map-value-over-256-rejected-and-256-delivers</summary>
[Category("AwsEvaluationSuite")]
public sealed class InputPathsMapValueOver256RejectedAnd256Delivers
{
    private const string Check = "input-paths-map-value-over-256-rejected-and-256-delivers";
    private const int PathMax = 256;
    private const string Head = "$.detail.";
    private const string Source = "com.example.ledger";
    private const string DetailType = "LedgerEntryPosted";

    // Detail keys sized so the JSON path naming them is exactly at, and one past, the limit.
    private static readonly string KeyAt = new('f', PathMax - Head.Length);
    private static readonly string KeyOver = new('f', PathMax + 1 - Head.Length);

    private static InputTransformer Transformer(string key) =>
        new() { InputPathsMap = new() { ["amount"] = Head + key }, InputTemplate = "{\"amount\": <amount>}" };

    /// <summary>
    /// PutTargets refuses an InputPathsMap path of 257 characters and adds no target, while a
    /// 256-character path is accepted and extracts its detail field into what the queue receives.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.input-paths-map-value-over-256-rejected-and-256-delivers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName("sim2real-xsvc-ipm-");
        var rule = FidelityContext.UniqueName("sim2real-xsvc-ipm-rule-");
        var queue = FidelityContext.UniqueName("sim2real-xsvc-ipm-q-");

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            State = RuleState.ENABLED,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source), ["detail-type"] = new JsonArray(DetailType) }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);

        // Removing both ids also covers a target wrongly added by the refused call.
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["at-limit", "over-limit"] }), NotFound));
        var accepted = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [new Target { Id = "at-limit", Arn = queueArn, InputTransformer = Transformer(KeyAt) }],
        });
        Ensure(accepted.FailedEntryCount == 0, $"the 256-character path was not accepted: {FailedTargets(accepted)}");

        var (code, message) = await Refusal(
            () => events.PutTargetsAsync(new PutTargetsRequest
            {
                Rule = rule,
                EventBusName = bus,
                Targets = [new Target { Id = "over-limit", Arn = queueArn, InputTransformer = Transformer(KeyOver) }],
            }),
            result => $"the call was expected to be refused but returned {FailedTargets(result)}");
        var expected = (
            "ValidationException",
            $"1 validation error detected: Value '{{amount={Head}{KeyOver}}}' at " +
            "'targets.1.member.inputTransformer.inputPathsMap' failed to satisfy constraint: Map value " +
            $"must satisfy constraint: [Member must have length less than or equal to {PathMax}, " +
            "Member must have length greater than or equal to 0]");
        Ensure((code, message) == expected, $"257-character path gave {Repr((code, message))}");

        var remaining = await TargetIds(ctx, rule, bus);
        Ensure(remaining.SequenceEqual(["at-limit"]), $"targets after the refusal were {Repr(remaining)}, expected only 'at-limit'");

        var amount = $"amt-{Guid.NewGuid():N}";
        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries =
            [
                new PutEventsRequestEntry
                {
                    EventBusName = bus,
                    Source = Source,
                    DetailType = DetailType,
                    Detail = Dumps(new JsonObject { [KeyAt] = amount, [KeyOver] = "unused" }),
                },
            ],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents failed: {EntriesRepr(sent)}");

        var bodies = await DrainUntil(ctx, url, 120);
        var decoded = bodies.Select(b => JsonNode.Parse(b)).ToList();
        Ensure(
            decoded.All(d => PyEqual(d, new JsonObject { ["amount"] = amount })),
            $"queue bodies were {Repr(decoded)}, expected each to be the extracted field only");
    }

    /// <summary>Bodies received from <paramref name="url"/> until the first non-empty batch or the deadline.</summary>
    private static async Task<List<string>> DrainUntil(FidelityContext ctx, string url, int deadlineS)
    {
        var clock = FidelityTime.StartNew();
        while (clock.Elapsed.TotalSeconds < deadlineS)
        {
            var msgs = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 10 })).Messages ?? [];
            if (msgs.Count > 0)
            {
                return [.. msgs.Select(m => m.Body)];
            }
        }

        throw Fail($"no transformed event reached the queue within {deadlineS}s");
    }
}
