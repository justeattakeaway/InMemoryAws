// Translated from behavioral/events__sqs/check_input_template_placeholder_is_never_rendered_as_an_object_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.input-template-placeholder-is-never-rendered-as-an-object-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class InputTemplatePlaceholderIsNeverRenderedAsAnObjectKey
{
    private const string Check = "input-template-placeholder-is-never-rendered-as-an-object-key";

    /// <summary>
    /// PutTargets refuses an InputTemplate whose placeholder sits in a JSON object-key position
    /// with ValidationException, and installs no target; the same placeholder used as a value on the
    /// same rule is accepted and delivers.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/APIReference/API_InputTransformer.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.input-template-placeholder-is-never-rendered-as-an-object-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var (url, arn) = await Queue(ctx, "sim2real-behav-q-");
        var source = FidelityContext.UniqueName("sim2real.tmplkey.");
        var rule = await Rule(ctx, events, new JsonObject { ["source"] = new JsonArray(source) });

        // Positive control on the same rule and queue: a placeholder used as a value.
        var ok = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            Targets = [new Target { Id = "value", Arn = arn, InputTransformer = new InputTransformer { InputPathsMap = new() { ["k"] = "$.detail.k" }, InputTemplate = "{\"tenant\": <k>}" } }],
        });
        Ensure(ok.FailedEntryCount == 0, $"PutTargets refused the value template: {FailedTargets(ok)}");

        var tenant = FidelityContext.UniqueName("tenant-");
        var bodies = new List<string>();
        bool Delivered() => bodies.Any(b => JsonNode.Parse(b)?["tenant"] is JsonValue v && v.TryGetValue<string>(out var s) && s == tenant);
        var clock = FidelityTime.StartNew();
        while (!Delivered() && clock.Elapsed.TotalSeconds < 120)
        {
            var sent = await events.PutEventsAsync(new PutEventsRequest
            {
                Entries = [new PutEventsRequestEntry { Source = source, DetailType = "sim2real-template", Detail = Dumps(new JsonObject { ["k"] = tenant }) }],
            });
            Ensure(sent.FailedEntryCount == 0, $"PutEvents refused the entry: {EntriesRepr(sent)}");
            bodies.AddRange(await Receive(ctx, url, want: 1, budgetS: 15));
        }

        Ensure(Delivered(), $"the value-template target never delivered {Repr(tenant)}; bodies {Repr(bodies)}");

        // Break exactly one thing: the same placeholder, moved into the object-key position.
        // EventBridge validates a template by substituting each placeholder with the literal text
        // "null" and parsing the result as JSON; here that substitution itself is invalid JSON.
        const string keyTemplate = "{<k>: \"v\"}";
        var rendered = keyTemplate.Replace("<k>", "null", StringComparison.Ordinal);
        var column = rendered.IndexOf("null", StringComparison.Ordinal) + 1;
        var keyPositionRefusal = (
            "ValidationException",
            $"Invalid InputTemplate for target key : [Source: (String)\"{rendered}\"; line: 1, column: {column}].");
        var got = await Refusal(
            () => events.PutTargetsAsync(new PutTargetsRequest
            {
                Rule = rule,
                Targets = [new Target { Id = "key", Arn = arn, InputTransformer = new InputTransformer { InputPathsMap = new() { ["k"] = "$.detail.k" }, InputTemplate = keyTemplate } }],
            }),
            result => $"expected {Repr(keyPositionRefusal)}, but the call succeeded: {FailedTargets(result)}");
        Ensure(got == keyPositionRefusal, $"expected {Repr(keyPositionRefusal)}, got {Repr(got)}");

        // Independent read: the refused call installed no "key" target; "value" is still the only one.
        var targetIds = Sorted(((await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = rule })).Targets ?? []).Select(t => t.Id));
        Ensure(targetIds.SequenceEqual(["value"]), $"the refused PutTargets must install no target, got target ids {Repr(targetIds)}");
    }

    /// <summary>(url, arn) of a new queue that EventBridge in this account may send to.</summary>
    private static async Task<(string Url, string Arn)> Queue(FidelityContext ctx, string prefix)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName(prefix), Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new()
            {
                ["Policy"] = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                        ["Action"] = "sqs:SendMessage",
                        ["Resource"] = arn,
                        ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = ctx.Account } },
                    }),
                }),
            },
        });
        return (url, arn);
    }

    /// <summary>Message bodies read from <paramref name="url"/> until <paramref name="want"/> arrived or <paramref name="budgetS"/> ran out.</summary>
    private static async Task<List<string>> Receive(FidelityContext ctx, string url, int want, double budgetS)
    {
        var sqs = ctx.Sqs;
        var output = new List<string>();
        var clock = FidelityTime.StartNew();
        while (output.Count < want && clock.Elapsed.TotalSeconds < budgetS)
        {
            foreach (var msg in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [])
            {
                output.Add(msg.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
            }
        }

        return output;
    }

    /// <summary>The name of a new default-bus rule; its cleanup removes its targets first.</summary>
    private static async Task<string> Rule(FidelityContext ctx, AmazonEventBridgeClient events, JsonObject pattern)
    {
        var name = FidelityContext.UniqueName("sim2real-behav-rule-");
        await events.PutRuleAsync(new PutRuleRequest { Name = name, EventPattern = Dumps(pattern), State = RuleState.ENABLED, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(
            async () =>
            {
                var ids = ((await events.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = name })).Targets ?? []).Select(t => t.Id).ToList();
                if (ids.Count > 0)
                {
                    await events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = name, Ids = ids });
                }

                await events.DeleteRuleAsync(new DeleteRuleRequest { Name = name });
            },
            NotFound));
        return name;
    }
}
