using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The subscriber-count checks' helpers (<c>sns__sqs</c>, group <c>subscriber-count</c> and its
/// neighbours): a topic and a queue under <c>sim2real-scn-</c> names, Subscribe with an explicit
/// Unsubscribe, a poll, ListSubscriptions narrowed to the check's own topics, the count of <c>sqs</c>
/// subscribers, and a topic's subscription counters. Each takes the region the Python passes.
/// </summary>
public static partial class SnsFidelity
{
    /// <summary>
    /// Poll <paramref name="probe"/> until <paramref name="predicate"/> holds for its result; return
    /// the final result (a timeout fails, naming the last result).
    /// </summary>
    public static async Task<T> Poll<T>(
        Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 60.0, double intervalS = 2.0,
        string description = "condition", Func<T, string>? repr = null)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(predicate);
        var deadline = FidelityTime.StartNew();
        T? last = default;
        while (deadline.Elapsed < TimeSpan.FromSeconds(timeoutS))
        {
            last = await probe();
            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"{description} not met within {timeoutS}s. Last result: {(last is null ? "None" : repr is null ? Py.Repr(last) : repr(last))}");
    }

    /// <summary>
    /// A topic named <c>sim2real-scn-subtopic-</c> plus a unique suffix (and <c>.fifo</c>), tagged
    /// <c>sim2real=<paramref name="tag"/></c> when one is given, deleted on cleanup. Returns its ARN.
    /// </summary>
    public static async Task<string> MakeTopic(FidelityContext ctx, string? region = null, bool fifo = false, string? tag = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sns = ctx.SnsClient(region);
        var request = new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-scn-subtopic-") + (fifo ? ".fifo" : ""),
            Attributes = fifo ? new() { ["FifoTopic"] = "true" } : [],
        };
        if (tag is not null)
        {
            request.Tags = [new() { Key = "sim2real", Value = tag }];
        }

        var arn = (await sns.CreateTopicAsync(request)).TopicArn;
        ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }));
        return arn;
    }

    /// <summary>
    /// A queue named <c>sim2real-scn-subq-</c> plus a unique suffix (and <c>.fifo</c>), tagged
    /// <c>sim2real=<paramref name="tag"/></c> when one is given, deleted on cleanup. With
    /// <paramref name="allowTopic"/>, the queue policy lets that topic send (see <see cref="AllowTopic"/>),
    /// and the policy is polled until it reads back. Returns (url, arn).
    /// </summary>
    public static async Task<(string Url, string Arn)> MakeQueue(
        FidelityContext ctx, string? region = null, bool fifo = false, string? allowTopic = null, string? tag = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Client(region);
        var request = new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-scn-subq-") + (fifo ? ".fifo" : ""),
            Attributes = fifo ? new() { ["FifoQueue"] = "true" } : [],
        };
        if (tag is not null)
        {
            request.Tags = new() { ["sim2real"] = tag };
        }

        var url = (await sqs.CreateQueueAsync(request)).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] }))
            .Attributes["QueueArn"];
        if (allowTopic is not null)
        {
            await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
            {
                QueueUrl = url, Attributes = new() { ["Policy"] = TopicOnlyPolicy(arn, allowTopic) },
            });
            await Poll(
                async () => (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] }))
                    .Attributes?.GetValueOrDefault("Policy"),
                p => !string.IsNullOrEmpty(p) && p.Contains(allowTopic, StringComparison.Ordinal),
                description: $"queue policy on {arn} names {allowTopic}");
        }

        return (url, arn);
    }

    /// <summary>
    /// Subscribe (no <c>ReturnSubscriptionArn</c>) and register an explicit Unsubscribe when an ARN
    /// came back; returns the SubscriptionArn. A deleted topic's subscriptions keep appearing in
    /// ListSubscriptions on AWS for well over 90 s, so teardown cannot rely on DeleteTopic alone.
    /// </summary>
    public static async Task<string> MakeSubscription(
        FidelityContext ctx, string topicArn, string protocol, string endpoint, string? region = null, Dictionary<string, string>? attributes = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sns = ctx.SnsClient(region);
        var request = new SubscribeRequest { TopicArn = topicArn, Protocol = protocol, Endpoint = endpoint };
        if (attributes is not null)
        {
            request.Attributes = attributes;
        }

        var arn = (await sns.SubscribeAsync(request)).SubscriptionArn;
        if (arn.StartsWith("arn:", StringComparison.Ordinal))
        {
            ctx.OnCleanup(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = arn }));
        }

        return arn;
    }

    /// <summary>Every subscription ListSubscriptions reports in the region, paginated.</summary>
    public static async Task<List<Subscription>> AllSubscriptions(FidelityContext ctx, string? region = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var output = new List<Subscription>();
        await foreach (var page in ctx.SnsClient(region).Paginators.ListSubscriptions(new ListSubscriptionsRequest()).Responses)
        {
            output.AddRange(page.Subscriptions ?? []);
        }

        return output;
    }

    /// <summary>ListSubscriptions narrowed to topics this check created.</summary>
    public static async Task<List<Subscription>> SubscriptionsOf(FidelityContext ctx, IEnumerable<string> topics, string? region = null)
    {
        var wanted = topics.ToHashSet();
        return (await AllSubscriptions(ctx, region)).Where(s => s.TopicArn is not null && wanted.Contains(s.TopicArn)).ToList();
    }

    /// <summary>ListSubscriptionsByTopic, paginated.</summary>
    public static async Task<List<Subscription>> ByTopic(FidelityContext ctx, string topicArn, string? region = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var output = new List<Subscription>();
        await foreach (var page in ctx.SnsClient(region).Paginators.ListSubscriptionsByTopic(new ListSubscriptionsByTopicRequest { TopicArn = topicArn }).Responses)
        {
            output.AddRange(page.Subscriptions ?? []);
        }

        return output;
    }

    /// <summary>The subscribers whose Protocol is <c>sqs</c>.</summary>
    public static int SqsCount(IEnumerable<Subscription> subs) => subs.Count(s => s.Protocol == "sqs");

    /// <summary>A listed subscription as boto3 hands it back, for assertion messages.</summary>
    public static Dictionary<string, object?> Row(Subscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        return new()
        {
            ["SubscriptionArn"] = subscription.SubscriptionArn, ["Owner"] = subscription.Owner, ["Protocol"] = subscription.Protocol,
            ["Endpoint"] = subscription.Endpoint, ["TopicArn"] = subscription.TopicArn,
        };
    }

    /// <summary>
    /// <c>_drain</c>: receive (and delete) until <paramref name="want"/> messages arrived or
    /// <paramref name="timeoutS"/> passed, long-polling 5 s with every message attribute; return them.
    /// </summary>
    public static async Task<List<Message>> Drain(FidelityContext ctx, string url, int want, double timeoutS = 90.0, string? region = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Client(region);
        var got = new List<Message>();
        var deadline = FidelityTime.StartNew();
        while (got.Count < want && deadline.Elapsed < TimeSpan.FromSeconds(timeoutS))
        {
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5, MessageAttributeNames = ["All"],
            });
            foreach (var m in resp.Messages ?? [])
            {
                got.Add(m);
                await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
            }
        }

        return got;
    }

    /// <summary>GetTopicAttributes' SubscriptionsConfirmed/Pending/Deleted, as Python's <c>{"confirmed", "pending", "deleted"}</c> dict.</summary>
    public static async Task<Dictionary<string, int>> Counters(FidelityContext ctx, string topicArn, string? region = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var attrs = (await ctx.SnsClient(region).GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topicArn })).Attributes;
        return new()
        {
            ["confirmed"] = int.Parse(attrs["SubscriptionsConfirmed"], System.Globalization.CultureInfo.InvariantCulture),
            ["pending"] = int.Parse(attrs["SubscriptionsPending"], System.Globalization.CultureInfo.InvariantCulture),
            ["deleted"] = int.Parse(attrs["SubscriptionsDeleted"], System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    /// <summary>A <see cref="Counters"/> dict as Python prints it: <c>{'confirmed': 0, 'pending': 0, 'deleted': 0}</c>.</summary>
    public static string CountersRepr(Dictionary<string, int> counters) => Py.Repr(counters);
}
