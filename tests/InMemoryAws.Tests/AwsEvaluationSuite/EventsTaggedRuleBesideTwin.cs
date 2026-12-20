using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The shape v1.0.4's <c>events</c> checks that tag each case and route two rules into one queue
/// share (each Python file has its own copy): TestEventPattern grades every case first; then a rule
/// with the pattern under test and a source-only twin each hand the queue <c>{"via": label, "tag":
/// &lt;detail.tag&gt;}</c> through an input transformer, the queue admits both rules
/// (<c>ArnEquals</c> on a list), every case rides one PutEvents with a unique tag, and the queue is
/// read until the twin delivered every tag and the rule every matching one, then held for
/// <c>max(10, 3 x elapsed)</c>. The final assertions stay with each check, as their wording differs.
/// </summary>
public static class EventsTaggedRuleBesideTwin
{
    /// <summary>One case: its name, the detail's fields besides the tag (a JSON object), Python's repr of what the TestEventPattern message shows, and whether the pattern matches.</summary>
    public sealed record Case(string Name, string Fields, string Shown, bool Want);

    /// <summary>
    /// What a check varies: its id, the resource label (<c>sim2real-{Label}-</c>, source
    /// <c>sim2real.{Label}.</c>), the pattern's <c>detail</c>, the cases, the detail type, the
    /// envelope's id and time, the route label of the rule under test, the target id, and how the
    /// timeout message names the twin and the rule.
    /// </summary>
    public sealed record Spec(
        string Check,
        string Label,
        string PatternDetail,
        IReadOnlyList<Case> Cases,
        string DetailType,
        string EnvelopeId,
        string Time,
        string Route,
        string TargetId,
        string TwinNoun,
        string RouteNoun);

    /// <summary>What the queue delivered: tags by route, every tag, and the tags of matching cases.</summary>
    public sealed record Outcome(Dictionary<string, HashSet<string>> Seen, HashSet<string> Every, HashSet<string> Matching)
    {
        /// <summary><c>seen.get(route, set())</c>.</summary>
        public HashSet<string> Of(string route) => Seen.TryGetValue(route, out var tags) ? tags : [];

        /// <summary><c>seen.get(route) == want</c>: an absent route equals nothing.</summary>
        public bool Is(string route, HashSet<string> want) => Seen.TryGetValue(route, out var tags) && tags.SetEquals(want);
    }

    /// <summary>Runs the check's TestEventPattern grading and live delivery; returns what was delivered.</summary>
    public static async Task<Outcome> Run(FidelityContext ctx, Spec spec)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(spec);
        var (events, sqs) = (ctx.Events, ctx.Sqs);
        var source = FidelityContext.UniqueName($"sim2real.{spec.Label}.");
        var pattern = new JsonObject { ["source"] = new JsonArray(source), ["detail"] = JsonNode.Parse(spec.PatternDetail) };
        foreach (var c in spec.Cases)
        {
            var got = await Verdict(ctx, pattern, Envelope(ctx, spec, source, Detail("probe", c)));
            Ensure(got == c.Want, $"TestEventPattern on {ReprStr(c.Name)} ({c.Shown}) returned {Repr(got)}, expected {Repr(c.Want)}");
        }

        var bus = FidelityContext.UniqueName($"sim2real-{spec.Label}-bus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(spec.Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName($"sim2real-{spec.Label}-q-"),
            Tags = new() { ["sim2real"] = spec.Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        // The source-only rule sees every event, so a tag it carries and the rule under test
        // lacks was withheld by the pattern itself.
        var routeArn = await RuleIntoQueue(ctx, spec, bus, spec.Route, pattern, queueArn);
        var allArn = await RuleIntoQueue(ctx, spec, bus, "all", new JsonObject { ["source"] = new JsonArray(source) }, queueArn);
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
                ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = new JsonArray(routeArn, allArn) } },
            }),
        };
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["Policy"] = Dumps(policy) } });

        var tagOf = spec.Cases.ToDictionary(c => c.Name, c => FidelityContext.UniqueName($"{c.Name}-"));
        var put = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. spec.Cases.Select(c => new PutEventsRequestEntry
            {
                EventBusName = bus,
                Source = source,
                DetailType = spec.DetailType,
                Detail = Dumps(Detail(tagOf[c.Name], c)),
            })],
        });
        Ensure(put.FailedEntryCount == 0, $"PutEvents failed entries: {EntriesRepr(put)}");
        var outcome = new Outcome([], [.. tagOf.Values], [.. spec.Cases.Where(c => c.Want).Select(c => tagOf[c.Name])]);
        var began = FidelityTime.StartNew();
        while (!(outcome.Every.IsSubsetOf(outcome.Of("all")) && outcome.Matching.IsSubsetOf(outcome.Of(spec.Route))))
        {
            Ensure(
                began.Elapsed.TotalSeconds < 150,
                $"after 150 s the {spec.TwinNoun} had {Repr(Sorted(outcome.Of("all")))} of {Repr(Sorted(outcome.Every))} " +
                $"and the {spec.RouteNoun} {Repr(Sorted(outcome.Of(spec.Route)))} of {Repr(Sorted(outcome.Matching))}");
            await Gather(sqs, url, outcome.Seen);
        }

        // Read on for three times the observed delivery time, so a late wrong delivery shows.
        var settle = Math.Max(10.0, 3.0 * began.Elapsed.TotalSeconds);
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < settle)
        {
            await Gather(sqs, url, outcome.Seen);
        }

        return outcome;
    }

    private static JsonObject Detail(string tag, Case c)
    {
        var body = new JsonObject { ["tag"] = tag };
        foreach (var (key, value) in JsonNode.Parse(c.Fields)!.AsObject())
        {
            body[key] = value?.DeepClone();
        }

        return body;
    }

    private static JsonObject Envelope(FidelityContext ctx, Spec spec, string source, JsonObject detail) => new()
    {
        ["version"] = "0",
        ["id"] = spec.EnvelopeId,
        ["detail-type"] = spec.DetailType,
        ["source"] = source,
        ["account"] = ctx.Account,
        ["time"] = spec.Time,
        ["region"] = ctx.Region,
        ["resources"] = new JsonArray(),
        ["detail"] = detail,
    };

    /// <summary>A rule on <paramref name="bus"/> handing the queue <c>{"via": label, "tag": &lt;detail.tag&gt;}</c>; returns its ARN.</summary>
    private static async Task<string> RuleIntoQueue(FidelityContext ctx, Spec spec, string bus, string label, JsonObject pattern, string queueArn)
    {
        var events = ctx.Events;
        var rule = FidelityContext.UniqueName($"sim2real-{spec.Label}-{label}-");
        var arn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = Dumps(pattern), Tags = Tags(spec.Check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        var added = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets =
            [
                new Target
                {
                    Id = spec.TargetId,
                    Arn = queueArn,
                    InputTransformer = new InputTransformer
                    {
                        InputPathsMap = new() { ["t"] = "$.detail.tag" },
                        InputTemplate = "{\"via\": \"" + label + "\", \"tag\": <t>}",
                    },
                },
            ],
        });
        Ensure(added.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(added)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = [spec.TargetId] }), NotFound));
        return arn;
    }

    /// <summary>One long poll; records each delivered tag under the rule that delivered it.</summary>
    private static async Task Gather(Amazon.SQS.IAmazonSQS sqs, string url, Dictionary<string, HashSet<string>> into)
    {
        foreach (var msg in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [])
        {
            var doc = JsonNode.Parse(msg.Body)!;
            var via = doc["via"]!.GetValue<string>();
            if (!into.TryGetValue(via, out var tags))
            {
                into[via] = tags = [];
            }

            tags.Add(doc["tag"]!.GetValue<string>());
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
        }
    }
}
