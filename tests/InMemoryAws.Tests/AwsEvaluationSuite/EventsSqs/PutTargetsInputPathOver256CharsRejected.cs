// Translated from behavioral/events__sqs/check_put_targets_input_path_over_256_chars_rejected.py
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

/// <summary>events__sqs.put-targets-input-path-over-256-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutTargetsInputPathOver256CharsRejected
{
    private const string Check = "put-targets-input-path-over-256-chars-rejected";
    private const string Source = "sim2real.inputpath.bounds";
    private const string DetailType = "PathLengthProbe";
    private const string Prefix = "$.detail.";

    /// <summary>
    /// A target InputPath of 257 characters is refused and leaves no target, while a 256-character
    /// path is stored verbatim and extracts exactly the addressed detail field into the delivered body.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-targets-input-path-over-256-chars-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;

        var bus = FidelityContext.UniqueName("sim2real-ipbus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var queue = FidelityContext.UniqueName("sim2real-ipq-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        var rule = FidelityContext.UniqueName("sim2real-iprule-");
        var pattern = new JsonObject { ["source"] = new JsonArray(Source), ["detail-type"] = new JsonArray(DetailType) };
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = Dumps(pattern), State = RuleState.ENABLED, Tags = Tags(Check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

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
                        ["Sid"] = "RuleDelivers",
                        ["Effect"] = "Allow",
                        ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                        ["Action"] = "sqs:SendMessage",
                        ["Resource"] = queueArn,
                        ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = ruleArn } },
                    }),
                }),
            },
        });

        var field = string.Concat(Enumerable.Repeat("selectedfield", 20))[..(256 - Prefix.Length)];
        var atLimit = Prefix + field;
        var overLimit = atLimit + "x";
        Ensure(atLimit.Length == 256 && overLimit.Length == 257, $"path lengths were {atLimit.Length} and {overLimit.Length}, expected 256 and 257");

        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["over-limit"] }), NotFound));
        var got = await Refusal(
            () => events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "over-limit", Arn = queueArn, InputPath = overLimit }] }),
            result => $"expected the call to be refused, but it succeeded: {FailedTargets(result)}");
        var want = (
            "ValidationException",
            $"1 validation error detected: Value '{overLimit}' at 'targets.1.member.inputPath' " +
            "failed to satisfy constraint: Member must have length less than or equal to 256");
        Ensure(got == want, $"a 257-character InputPath answered {Repr(got)}, expected {Repr(want)}");

        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "at-limit", Arn = queueArn, InputPath = atLimit }] });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["at-limit"] }), NotFound));
        Ensure(put.FailedEntryCount == 0, $"a 256-character InputPath was refused: {FailedTargets(put)}");

        var targets = (await Targets(ctx, rule, bus)).ToDictionary(t => t.Id);
        Ensure(Sorted(targets.Keys).SequenceEqual(["at-limit"]), $"the rule holds targets {Repr(Sorted(targets.Keys))}; only the 256-character one was accepted");
        var stored = targets["at-limit"].InputPath;
        Ensure(stored == atLimit, $"the stored InputPath was {Repr(stored)}, expected the path sent");

        var marker = FidelityContext.UniqueName("order-");
        var selected = new JsonObject { ["order"] = marker, ["quantity"] = 3, ["lines"] = new JsonArray("a", "b") };
        var detail = new JsonObject { [field] = selected.DeepClone(), ["ignored"] = new JsonObject { ["order"] = "not-this-one" } };
        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = DetailType, Detail = Dumps(detail) }],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents reported a failed entry: {EntriesRepr(sent)}");

        var messages = await AwaitMessage(ctx, url);
        var bodies = messages.Select(m => JsonNode.Parse(m.Body)).ToList();

        // Delivery is at least once, so a duplicate is legal; every body must be the selected field.
        Ensure(bodies.Count > 0 && bodies.All(b => PyEqual(b, selected)), $"the queue received {Repr(bodies)}; the 256-character path selects only {Repr(selected)}");
    }

    /// <summary>Long-poll the queue until a message arrives; raise when none does.</summary>
    private static async Task<List<Message>> AwaitMessage(FidelityContext ctx, string url, int attempts = 12)
    {
        for (var i = 0; i < attempts; i++)
        {
            var got = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 10 })).Messages;
            if (got is { Count: > 0 })
            {
                return got;
            }
        }

        throw Fail($"no event reached the queue in {attempts} long polls of 10 s");
    }
}
