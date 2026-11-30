// Translated from behavioral/events__sqs/check_put_targets_input_over_8192_chars_rejected_while_8192_is_delivered_verbatim.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-targets-input-over-8192-chars-rejected-while-8192-is-delivered-verbatim</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsInputOver8192CharsRejectedWhile8192IsDeliveredVerbatim
{
    private const string Check = "put-targets-input-over-8192-chars-rejected-while-8192-is-delivered-verbatim";

    /// <summary>A JSON object of exactly <paramref name="length"/> ASCII characters.</summary>
    private static string ConstantInput(int length)
    {
        const string doc = "{\"pad\":\"\"}";
        return doc[..^2] + new string('q', length - doc.Length) + doc[^2..];
    }

    /// <summary>
    /// A target's constant Input may hold at most 8192 characters: 8193 is refused and attaches
    /// nothing, while exactly 8192 is stored unchanged and replaces each matched event in delivery.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-targets-input-over-8192-chars-rejected-while-8192-is-delivered-verbatim")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-xsvc-evbinput-");

        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = stem, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = queueUrl }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = stem, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = stem }), NotFound));
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = stem,
            EventBusName = stem,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray($"{stem}.src") }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = stem, EventBusName = stem }), NotFound));
        await AllowEventBridge(ctx, queueUrl, queueArn, ruleArn);

        ctx.OnCleanup(Teardown(
            async () =>
            {
                var ids = (await Targets(ctx, stem, stem)).Select(t => t.Id).ToList();
                if (ids.Count > 0)
                {
                    await events.RemoveTargetsAsync(new RemoveTargetsRequest { EventBusName = stem, Rule = stem, Ids = ids, Force = true });
                }
            },
            NotFound));

        var tooLong = ConstantInput(8193);
        var got = await Refusal(
            () => events.PutTargetsAsync(new PutTargetsRequest { EventBusName = stem, Rule = stem, Targets = [new Target { Id = "constant", Arn = queueArn, Input = tooLong }] }),
            result => $"PutTargets was expected to be refused but returned {FailedTargets(result)}");
        var want = (
            "ValidationException",
            $"1 validation error detected: Value '{tooLong}' at 'targets.1.member.input' failed to " +
            "satisfy constraint: Member must have length less than or equal to 8192");
        Ensure(got == want, $"an 8193-character Input gave {Repr(got.Code)} ending {Repr(Tail(got.Message ?? "", 120))}");
        Ensure((await Targets(ctx, stem, stem)).Count == 0, "the refused PutTargets attached a target");

        var atLimit = ConstantInput(8192);
        var put = await events.PutTargetsAsync(new PutTargetsRequest
        {
            EventBusName = stem,
            Rule = stem,
            Targets =
            [
                new Target
                {
                    Id = "constant",
                    Arn = queueArn,
                    Input = atLimit,
                    RetryPolicy = new RetryPolicy { MaximumRetryAttempts = 3, MaximumEventAgeInSeconds = 300 },
                },
            ],
        });
        Ensure(put.FailedEntryCount == 0 && put.FailedEntries is { Count: 0 }, $"8192 chars refused: {Repr(put.FailedEntryCount)} {FailedTargets(put)}");
        var stored = await Targets(ctx, stem, stem);
        Ensure(
            stored.Count == 1 && stored[0].Id == "constant" && stored[0].Input == atLimit,
            $"the stored target differs: ids {Repr(stored.Select(t => t.Id).ToList())}, input lengths {Repr(stored.Select(t => (t.Input ?? "").Length).ToList())}");

        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = stem, Source = $"{stem}.src", DetailType = "padded", Detail = Dumps(new JsonObject { ["marker"] = stem }) }],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused the event: {EntriesRepr(sent)}");

        var body = (await ReceiveOne(ctx, queueUrl)).Body;
        Ensure(
            body == atLimit,
            $"the delivered body has {body.Length} characters and starts {Repr(body[..Math.Min(40, body.Length)])}; expected the 8192-character constant Input in place of the event");
    }

    private static string Tail(string s, int n) => s.Length <= n ? s : s[^n..];

    /// <summary>The first message delivered to <paramref name="url"/>, long-polling until <paramref name="budgetS"/> runs out.</summary>
    private static async Task<Message> ReceiveOne(FidelityContext ctx, string url, double budgetS = 120.0)
    {
        var clock = FidelityTime.StartNew();
        while (clock.Elapsed.TotalSeconds < budgetS)
        {
            var msgs = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 10 })).Messages;
            if (msgs is { Count: > 0 })
            {
                return msgs[0];
            }
        }

        throw Fail($"no message reached the target queue within {Repr(budgetS)}s");
    }
}
