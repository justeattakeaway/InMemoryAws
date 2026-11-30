// Translated from behavioral/events__sqs/check_input_template_of_8192_characters_delivers_rendered_and_8193_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.input-template-of-8192-characters-delivers-rendered-and-8193-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class InputTemplateOf8192CharactersDeliversRenderedAnd8193Rejected
{
    private const string Check = "input-template-of-8192-characters-delivers-rendered-and-8193-rejected";
    private const string Source = "sim2real.template.check";
    private const string Head = "{\"m\":<m>,\"p\":\"";
    private const string Tail = "\"}";

    /// <summary>A JSON template of exactly <paramref name="length"/> characters and the padding string it carries.</summary>
    private static (string Template, string Pad) Template(int length)
    {
        var padLength = length - Head.Length - Tail.Length;
        var pad = string.Concat(Enumerable.Repeat("0123456789abcdef", (padLength / 16) + 1))[..padLength];
        return (Head + pad + Tail, pad);
    }

    /// <summary>
    /// A rule target with an 8192-character InputTemplate delivers the template rendered with the
    /// event's value, and an 8193-character template is refused without replacing the stored one.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.input-template-of-8192-characters-delivers-rendered-and-8193-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var sqs = ctx.Sqs;

        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-tmpl-"), Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = queueUrl }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        var bus = FidelityContext.UniqueName("sim2real-tmpl-bus-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var rule = FidelityContext.UniqueName("sim2real-tmpl-rule-");
        var ruleArn = (await ev.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source) }),
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, queueUrl, queueArn, ruleArn);

        var (atLimit, pad) = Template(8192);
        var put = await ev.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets = [new Target { Id = "render", Arn = queueArn, InputTransformer = new InputTransformer { InputPathsMap = new() { ["m"] = "$.detail.marker" }, InputTemplate = atLimit } }],
        });
        ctx.OnCleanup(Teardown(() => ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["render"] }), NotFound));
        Ensure(put.FailedEntryCount == 0, $"the 8192-character template was not stored: {FailedTargets(put)}");

        var (pastLimit, _) = Template(8193);
        var got = await Refusal(
            () => ev.PutTargetsAsync(new PutTargetsRequest
            {
                Rule = rule,
                EventBusName = bus,
                Targets = [new Target { Id = "render", Arn = queueArn, InputTransformer = new InputTransformer { InputPathsMap = new() { ["m"] = "$.detail.marker" }, InputTemplate = pastLimit } }],
            }),
            answer => $"the call was expected to be refused but returned {FailedTargets(answer)}");
        Ensure(
            got == ("ValidationException",
                $"1 validation error detected: Value '{pastLimit}' at " +
                "'targets.1.member.inputTransformer.inputTemplate' failed to satisfy constraint: " +
                "Member must have length less than or equal to 8192"),
            $"an 8193-character template was answered with {Repr(got.Code)} / {Repr((got.Message ?? "")[..Math.Min(200, (got.Message ?? "").Length)])}");

        var targets = (await ev.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule, EventBusName = bus })).Targets ?? [];
        var kept = targets.Where(t => t.Id == "render").Select(t => t.InputTransformer?.InputTemplate ?? "").ToList();
        Ensure(kept.SequenceEqual([atLimit]), $"after the refused update the target holds templates of lengths {Repr(kept.Select(k => k.Length).ToList())}");

        var marker = FidelityContext.UniqueName("mark-");
        var sent = await ev.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = "template-limit", Detail = Dumps(new JsonObject { ["marker"] = marker }) }],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents did not accept the event: {EntriesRepr(sent)}");

        var body = await FirstBody(ctx, queueUrl);
        Ensure(
            body.Length == 8192 - "<m>".Length + Dumps(JsonValue.Create(marker)).Length,
            $"the delivered body has {body.Length} characters, not the template's with the value inlined");
        var rendered = Parse(body);
        Ensure(
            PyEqual(rendered, new JsonObject { ["m"] = marker, ["p"] = pad }),
            $"the delivered body rendered to keys {Repr(Sorted(rendered.Select(kv => kv.Key)))} with m={Repr(rendered["m"])}");
    }

    /// <summary>The body of the first message the queue yields within <paramref name="budgetS"/> seconds.</summary>
    private static async Task<string> FirstBody(FidelityContext ctx, string url, double budgetS = 120.0)
    {
        var clock = FidelityTime.StartNew();
        while (clock.Elapsed.TotalSeconds < budgetS)
        {
            var got = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 10 })).Messages ?? [];
            if (got.Count > 0)
            {
                return got[0].Body;
            }
        }

        throw Fail($"no message reached the target queue within {Repr(budgetS)}s");
    }
}
