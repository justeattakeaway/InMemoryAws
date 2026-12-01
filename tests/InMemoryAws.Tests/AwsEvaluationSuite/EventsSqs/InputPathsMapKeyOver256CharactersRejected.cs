// Translated from behavioral/events__sqs/check_input_paths_map_key_over_256_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.input-paths-map-key-over-256-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class InputPathsMapKeyOver256CharactersRejected
{
    private const string Check = "input-paths-map-key-over-256-characters-rejected";
    private const int KeyMax = 256;
    private const string Source = "sim2real.pathkey";

    /// <summary>
    /// An InputPathsMap key of 257 characters is refused and attaches nothing; a 256-character
    /// key is accepted and its placeholder is filled from the event delivered to the queue.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.input-paths-map-key-over-256-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName("sim2real-pathkey-bus-");
        var rule = FidelityContext.UniqueName("sim2real-pathkey-rule-");
        var queue = FidelityContext.UniqueName("sim2real-pathkey-q-");
        var marker = FidelityContext.UniqueName("m-");

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(Source) }),
            State = RuleState.ENABLED,
            Tags = Tags(Check),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        await AllowEventBridge(ctx, url, queueArn, ruleArn);

        var overKey = new string('k', KeyMax + 1);
        var got = await Refusal(
            () => events.PutTargetsAsync(new PutTargetsRequest
            {
                Rule = rule,
                EventBusName = bus,
                Targets =
                [
                    new Target
                    {
                        Id = "over",
                        Arn = queueArn,
                        InputTransformer = new InputTransformer
                        {
                            InputPathsMap = new() { [overKey] = "$.detail.marker" },
                            InputTemplate = $"{{\"m\": <{overKey}>}}",
                        },
                    },
                ],
            }),
            result => $"the call was expected to be refused but succeeded: {FailedTargets(result)}");
        var expected = (
            "ValidationException",
            $"1 validation error detected: Value '{{{overKey}=$.detail.marker}}' at " +
            "'targets.1.member.inputTransformer.inputPathsMap' failed to satisfy constraint: " +
            $"Map keys must satisfy constraint: [Member must have length less than or equal to " +
            $"{KeyMax}, Member must have length greater than or equal to 1, Member must satisfy " +
            "regular expression pattern: [A-Za-z0-9\\_\\-]+]");
        Ensure(got == expected, $"a {overKey.Length}-character key gave {Repr(got)}, expected {Repr(expected)}");
        Ensure((await Targets(ctx, rule, bus)).Count == 0, "the refused PutTargets left a target on the rule");

        var key = new string('k', KeyMax);
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["at-limit"] }), NotFound));
        var ok = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets =
            [
                new Target
                {
                    Id = "at-limit",
                    Arn = queueArn,
                    InputTransformer = new InputTransformer
                    {
                        InputPathsMap = new() { [key] = "$.detail.marker" },
                        InputTemplate = $"{{\"m\": <{key}>}}",
                    },
                },
            ],
        });
        Ensure(ok.FailedEntryCount == 0, $"the 256-character key was refused: {FailedTargets(ok)}");
        var stored = await Targets(ctx, rule, bus);
        Ensure(
            stored.Count == 1 && stored[0].InputTransformer?.InputPathsMap is { Count: 1 } map && map.GetValueOrDefault(key) == "$.detail.marker",
            $"ListTargetsByRule holds {stored.Count} target(s); the stored map is not the one sent");

        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = Source, DetailType = "path key", Detail = Dumps(new JsonObject { ["marker"] = marker }) }],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents failed an entry: {EntriesRepr(sent)}");

        var body = JsonNode.Parse(await FirstBody(ctx, url));
        Ensure(PyEqual(body, new JsonObject { ["m"] = marker }), $"the queue received {Repr(body)}, expected the transformed {{'m': marker}}");
    }

    /// <summary>The body of the first message to reach <paramref name="url"/>; delivery is asynchronous.</summary>
    private static async Task<string> FirstBody(FidelityContext ctx, string url, double budgetS = 120.0)
    {
        var clock = FidelityTime.StartNew();
        while (clock.Elapsed.TotalSeconds < budgetS)
        {
            var msgs = (await ctx.Sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 10 })).Messages ?? [];
            if (msgs.Count > 0)
            {
                return msgs[0].Body;
            }
        }

        throw Fail($"no event reached the queue within {budgetS.ToString("0", CultureInfo.InvariantCulture)}s");
    }
}
