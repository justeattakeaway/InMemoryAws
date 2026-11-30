using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The setup v1.0.2's single-rule pattern checks share (cidr IPv6, numeric equals, nested <c>$or</c>;
/// each Python file carries its own copy): a bus, a rule and a queue all named
/// <c>sim2real-{slug}-...</c>, the rule matching events from <c>sim2real.{bus}</c>, its one target
/// <c>sink</c> the queue, and <c>_received</c>: the <c>detail.case</c> of every message from that
/// source, deleting all it reads.
/// </summary>
public static class EventsSingleRuleSink
{
    /// <summary>The bus, its source and its sink queue, before the rule exists.</summary>
    public sealed record Sink(string Bus, string Source, string QueueUrl, string QueueArn);

    /// <summary>A bus <c>{prefix}{unique}</c> and a queue of the same name; the source is <c>sim2real.{bus}</c>.</summary>
    public static async Task<Sink> Create(FidelityContext ctx, string check, string prefix)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var events = ctx.Events;
        var sqs = ctx.Sqs;
        var bus = FidelityContext.UniqueName(prefix);
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var url = (await sqs.CreateQueueAsync(new Amazon.SQS.Model.CreateQueueRequest { QueueName = bus, Tags = new() { ["sim2real"] = check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), QueueGone));
        var arn = (await sqs.GetQueueAttributesAsync(new Amazon.SQS.Model.GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return new Sink(bus, $"sim2real.{bus}", url, arn);
    }

    /// <summary>
    /// PutRule named after the bus with <paramref name="pattern"/>; its cleanup removes the target
    /// and deletes it. Returns the rule ARN.
    /// </summary>
    public static async Task<string> PutRule(FidelityContext ctx, Sink sink, string check, string pattern)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(sink);
        var events = ctx.Events;
        var bus = sink.Bus;
        var arn = (await events.PutRuleAsync(new PutRuleRequest { Name = bus, EventBusName = bus, EventPattern = pattern, Tags = Tags(check) })).RuleArn;
        ctx.OnCleanup(Teardown(
            async () =>
            {
                await events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = bus, EventBusName = bus, Ids = ["sink"] });
                await events.DeleteRuleAsync(new DeleteRuleRequest { Name = bus, EventBusName = bus });
            },
            NotFound));
        return arn;
    }

    /// <summary>The queue policy admitting only the rule, then the rule's one target <c>sink</c>, the queue.</summary>
    public static async Task Target(FidelityContext ctx, Sink sink, string ruleArn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(sink);
        await AllowEventBridge(ctx, sink.QueueUrl, sink.QueueArn, ruleArn);
        var put = await ctx.Events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = sink.Bus,
            EventBusName = sink.Bus,
            Targets = [new Target { Id = "sink", Arn = sink.QueueArn }],
        });
        Ensure((put.FailedEntryCount ?? 0) == 0, $"PutTargets failed: {FailedTargets(put)}");
    }

    /// <summary>
    /// The cases the queue receives: read until every one of <paramref name="want"/> arrived (giving
    /// up at <c>max(30, min(180, time_left() - 60))</c> seconds with <paramref name="notArrived"/>,
    /// which is given what was seen), then for three times that latency more, so a late delivery is caught.
    /// </summary>
    public static async Task<HashSet<string>> Collect(FidelityContext ctx, Sink sink, HashSet<string> want, Func<List<string>, string> notArrived)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(want);
        ArgumentNullException.ThrowIfNull(notArrived);
        var seen = new List<string>();
        var start = FidelityTime.StartNew();
        var deadline = TimeSpan.FromSeconds(Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 60)));
        while (!want.IsSubsetOf(seen))
        {
            seen.AddRange(await Received(ctx, sink));
            if (start.Elapsed > deadline)
            {
                throw Fail(notArrived(Sorted(seen.ToHashSet())));
            }
        }

        var holdUntil = start.Elapsed + TimeSpan.FromSeconds(Math.Max(10.0, 3 * start.Elapsed.TotalSeconds));
        while (start.Elapsed < holdUntil)
        {
            seen.AddRange(await Received(ctx, sink));
        }

        return [.. seen];
    }

    /// <summary>Cases carried by one receive's messages from the sink's source; every message read is deleted.</summary>
    private static async Task<List<string>> Received(FidelityContext ctx, Sink sink) =>
        [.. (await ReceiveBodies(ctx, sink.QueueUrl, 2, delete: true))
            .Where(b => b?["source"]?.GetValue<string>() == sink.Source)
            .Select(b => DetailString(b, "case")!)];
}
