using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using EventBridgeTag = Amazon.EventBridge.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What v1.0.5's PutEvents, <c>$or</c> and repeated-key checks each define for themselves, once: a
/// tagged bus and queue, a rule whose one target is a queue admitting only that rule, one receive's
/// envelopes (each message deleted), and the shape of an EventId.
/// </summary>
public static partial class EventsRoutedQueues
{
    /// <summary>The codes most of the checks accept from deleting a queue that is already gone.</summary>
    public static readonly string[] QueueGoneCodes = [QueueGone, "QueueDoesNotExist"];

    /// <summary>A queue: its name, URL and ARN.</summary>
    public sealed record Queue(string Name, string Url, string Arn);

    /// <summary>A bus named <paramref name="prefix"/> plus a unique suffix, carrying one tag; deleted at cleanup.</summary>
    public static async Task<(string Name, string Arn)> NewBus(FidelityContext ctx, string prefix, string tagValue, string tagKey = "sim2real")
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var events = ctx.Events;
        var name = FidelityContext.UniqueName(prefix);
        var arn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = name, Tags = OneTag(tagKey, tagValue) })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = name }), NotFound));
        return (name, arn);
    }

    /// <summary>
    /// A queue named <paramref name="prefix"/> plus a unique suffix, carrying one tag; deleted at
    /// cleanup, where <paramref name="goneCodes"/> (<see cref="QueueGone"/> alone by default) mean it is already gone.
    /// </summary>
    public static async Task<Queue> NewQueue(FidelityContext ctx, string prefix, string tagValue, string tagKey = "sim2real", string[]? goneCodes = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName(prefix);
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { [tagKey] = tagValue } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), goneCodes ?? [QueueGone]));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return new Queue(name, url, arn);
    }

    /// <summary>
    /// A rule on <paramref name="bus"/> named <paramref name="prefix"/> plus a unique suffix; deleted at
    /// cleanup. It carries one tag, or none when <paramref name="tagValue"/> is <see langword="null"/>.
    /// </summary>
    public static async Task<(string Name, string Arn)> NewRule(
        FidelityContext ctx, string bus, string prefix, string pattern, string? tagValue, string tagKey = "sim2real", RuleState? state = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var events = ctx.Events;
        var name = FidelityContext.UniqueName(prefix);
        var arn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = name,
            EventBusName = bus,
            EventPattern = pattern,
            State = state,
            Tags = tagValue is null ? null : OneTag(tagKey, tagValue),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = bus }), NotFound));
        return (name, arn);
    }

    /// <summary>
    /// Sets the queue's policy to admit <paramref name="ruleArn"/> alone (its statement named
    /// <paramref name="sid"/>, if given), then makes the queue the rule's one target. A refused entry
    /// fails the check with <paramref name="refused"/> followed by the failed entries; with none given,
    /// PutTargets is not graded.
    /// </summary>
    public static async Task Point(
        FidelityContext ctx, string bus, string rule, string ruleArn, Queue queue, string targetId, string? refused, string? sid = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(queue);
        var events = ctx.Events;
        var statement = new JsonObject();
        if (sid is not null)
        {
            statement["Sid"] = sid;
        }

        statement["Effect"] = "Allow";
        statement["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" };
        statement["Action"] = "sqs:SendMessage";
        statement["Resource"] = queue.Arn;
        statement["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = ruleArn } };
        await ctx.Sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = queue.Url,
            Attributes = new() { ["Policy"] = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(statement) }) },
        });
        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = targetId, Arn = queue.Arn }] });
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = [targetId] }), NotFound));
        if (refused is not null)
        {
            Ensure(put.FailedEntryCount == 0, $"{refused}: {FailedTargets(put)}");
        }
    }

    /// <summary>The queue's URL ends in the account and its name, and its ARN names this region, the account and its name.</summary>
    public static void EnsureQueueShape(FidelityContext ctx, Queue queue)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(queue);
        var name = Regex.Escape(queue.Name);
        Ensure(
            Regex.IsMatch(queue.Url, $@"\Ahttps?://\S+/{ctx.Account}/{name}\z"),
            $"CreateQueue returned a URL that does not end in the account and queue name: {Repr(queue.Url)}");
        Ensure(
            Regex.IsMatch(queue.Arn, $@"\Aarn:[^:]+:sqs:{Regex.Escape(ctx.Region)}:{ctx.Account}:{name}\z"),
            $"the queue's QueueArn has an unexpected shape: {Repr(queue.Arn)}");
    }

    /// <summary>The ARN PutRule returned names this region, the account, the bus and the rule.</summary>
    public static void EnsureRuleArnShape(FidelityContext ctx, string bus, string rule, string ruleArn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        Ensure(
            Regex.IsMatch(ruleArn, $@"\Aarn:[^:]+:events:{Regex.Escape(ctx.Region)}:{ctx.Account}:rule/{Regex.Escape(bus)}/{Regex.Escape(rule)}\z"),
            $"PutRule returned a RuleArn with an unexpected shape: {Repr(ruleArn)}");
    }

    /// <summary><c>_read_rule</c>: DescribeRule for a rule just put, retried while it is not yet visible (at most 10 reads).</summary>
    public static async Task<DescribeRuleResponse> ReadRule(FidelityContext ctx, string name, string bus)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var (rule, error) = await FidelityContext.Capture(() => ctx.Events.DescribeRuleAsync(new DescribeRuleRequest { Name = name, EventBusName = bus }));
            if (error is null)
            {
                return rule!;
            }

            if (error.Code != NotFound || attempt == 9)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0, 0.25 * Math.Pow(2, attempt))));
        }

        throw Fail($"rule {Repr(name)} never became visible");
    }

    /// <summary>The InvalidEventPatternException a one-line pattern is refused with, at the parser's 1-based <paramref name="column"/>.</summary>
    public static (string? Code, string? Message) PatternRefusal(string pattern, string reason, int column) => (
        "InvalidEventPatternException",
        $"Event pattern is not valid. Reason: {reason}\n at [Source: (String)\"{pattern}\"; line: 1, column: {column}]");

    /// <summary>One receive's envelopes, each message deleted once read.</summary>
    public static async Task<List<JsonObject>> Pull(FidelityContext ctx, string url, int waitSeconds, int? visibilityTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Sqs;
        var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url,
            MaxNumberOfMessages = 10,
            WaitTimeSeconds = waitSeconds,
            VisibilityTimeout = visibilityTimeout,
        });
        var envelopes = new List<JsonObject>();
        foreach (var m in got.Messages ?? [])
        {
            envelopes.Add(Parse(m.Body));
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return envelopes;
    }

    /// <summary>
    /// The wait for a receive that ends by <paramref name="secondsLeft"/>, at most 5 seconds. Rounded up
    /// where upstream truncates: the last second of a window is one long poll, not a tight loop of short polls.
    /// </summary>
    public static int WaitWithin(double secondsLeft) => (int)Math.Ceiling(Math.Max(0.0, Math.Min(5.0, secondsLeft)));

    /// <summary>One entry sent alone, or several, as PutEvents takes them.</summary>
    public static Task<PutEventsResponse> Put(FidelityContext ctx, params PutEventsRequestEntry[] entries)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.Events.PutEventsAsync(new PutEventsRequest { Entries = [.. entries] });
    }

    /// <summary>Whether <paramref name="id"/> is a lower-case UUID.</summary>
    public static bool IsEventId(string? id) => id is not null && LowerCaseUuid().IsMatch(id);

    /// <summary><c>set(entry) == {"EventId"}</c>.</summary>
    public static bool HasEventIdAlone(PutEventsResultEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.EventId is not null && entry.ErrorCode is null && entry.ErrorMessage is null;
    }

    /// <summary>A PutEvents result entry as the Python's <c>{entry!r}</c> prints it.</summary>
    public static string EntryText(PutEventsResultEntry entry) => Repr(EntryRepr(entry));

    /// <summary>The string at <c>envelope["detail"][key]</c>, which must be there.</summary>
    public static string DetailText(JsonObject envelope, string key)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return envelope["detail"]![key]!.GetValue<string>();
    }

    private static List<EventBridgeTag> OneTag(string key, string value) => [new EventBridgeTag { Key = key, Value = value }];

    [GeneratedRegex(@"\A[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z")]
    private static partial Regex LowerCaseUuid();
}
