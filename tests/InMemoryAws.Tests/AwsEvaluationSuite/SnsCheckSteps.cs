using System.Globalization;
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the SNS checks of v1.0.5 share beyond <see cref="SnsFidelity"/>: the shape assertions on every
/// ARN and queue URL they are handed, a topic and a queue under exact names, and their bounded waits.
/// </summary>
public static class SnsCheckSteps
{
    /// <summary>The pattern of a lowercase UUID.</summary>
    public const string UuidPattern = "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}";

    /// <summary><c>re.fullmatch(pattern, text)</c>.</summary>
    public static bool FullMatch(string pattern, string? text) => text is not null && Regex.IsMatch(text, $@"\A(?:{pattern})\z");

    /// <summary>
    /// Whether <paramref name="arn"/> names <paramref name="name"/> of <paramref name="service"/> in the
    /// check's region and account: <c>re.fullmatch(rf"arn:[^:]+:sns:{region}:{account}:{name}", arn)</c>.
    /// </summary>
    public static bool IsArnOf(FidelityContext ctx, string service, string name, string? arn, string partition = "[^:]+")
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return FullMatch($"arn:{partition}:{service}:{Regex.Escape(ctx.Region)}:{ctx.Account}:{Regex.Escape(name)}", arn);
    }

    /// <summary>Whether <paramref name="arn"/> names a topic whose name is <paramref name="prefix"/> and more.</summary>
    public static bool IsTopicArnWithPrefix(FidelityContext ctx, string prefix, string arn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return FullMatch($"arn:[^:]+:sns:{Regex.Escape(ctx.Region)}:{ctx.Account}:{prefix}.+", arn);
    }

    /// <summary><c>arn.split(":")[:5]</c>.</summary>
    public static List<string> ArnHead(string arn)
    {
        ArgumentNullException.ThrowIfNull(arn);
        return arn.Split(':').Take(5).ToList();
    }

    /// <summary><c>max(floor, min(cap, ctx.time_left() - reserve))</c>, in seconds.</summary>
    public static double Within(FidelityContext ctx, double floor, double cap, double reserve)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Math.Max(floor, Math.Min(cap, ctx.TimeLeftSeconds - reserve));
    }

    /// <summary>A number of seconds as Python's <c>f"{s:.0f}"</c>.</summary>
    public static string Seconds(double seconds) => Math.Round(seconds, MidpointRounding.ToEven).ToString("F0", CultureInfo.InvariantCulture);

    /// <summary>Whether <paramref name="seconds"/> have passed on <paramref name="clock"/>: <c>time.monotonic() - start > seconds</c>.</summary>
    public static bool Past(FidelityStopwatch clock, double seconds)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return clock.Elapsed.TotalSeconds > seconds;
    }

    /// <summary>A topic named exactly <paramref name="name"/>, with its DeleteTopic registered; returns the ARN.</summary>
    public static async Task<string> CreateTopicNamed(
        FidelityContext ctx, string name, string? tag = null, Dictionary<string, string>? attributes = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sns = ctx.Sns;
        var request = new CreateTopicRequest { Name = name };
        if (tag is not null)
        {
            request.Tags = [new() { Key = "sim2real", Value = tag }];
        }

        if (attributes is not null)
        {
            request.Attributes = attributes;
        }

        var arn = (await sns.CreateTopicAsync(request)).TopicArn;
        DeleteTopicAtEnd(ctx, arn);
        return arn;
    }

    /// <summary>Register a DeleteTopic of <paramref name="arn"/> that treats only NotFound as already gone.</summary>
    public static void DeleteTopicAtEnd(FidelityContext ctx, string arn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sns = ctx.Sns;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound"));
    }

    /// <summary>
    /// Register an <c>ArchivePolicy</c> of <c>{}</c>: an archiving topic refuses DeleteTopic, so LIFO
    /// clears the policy before the delete registered earlier.
    /// </summary>
    public static void StopArchivingAtEnd(FidelityContext ctx, string arn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sns = ctx.Sns;
        ctx.OnCleanup(Teardown(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = arn, AttributeName = "ArchivePolicy", AttributeValue = "{}",
        }), "NotFound"));
    }

    /// <summary>The topic's attributes.</summary>
    public static async Task<Dictionary<string, string>> TopicAttributes(FidelityContext ctx, string arn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return (await ctx.Sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn })).Attributes ?? [];
    }

    /// <summary>One attribute of a subscription, or <see langword="null"/>.</summary>
    public static async Task<string?> SubscriptionAttribute(FidelityContext ctx, string arn, string name)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return (await ctx.Sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = arn }))
            .Attributes?.GetValueOrDefault(name);
    }

    /// <summary><c>_topic_arn</c>: assert <paramref name="arn"/> is the SNS ARN of topic <paramref name="name"/>; returns its partition.</summary>
    public static string TopicPartition(FidelityContext ctx, string arn, string name)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        Ensure(IsArnOf(ctx, "sns", name, arn, "aws[a-z-]*"),
            $"TopicArn {Py.Repr(arn)} is not the SNS ARN of topic {Py.Repr(name)} in {ctx.Region}");
        return arn.Split(':')[1];
    }

    /// <summary><c>_message_id</c>: assert a publish answer carries a UUID-shaped MessageId and return it.</summary>
    public static string UuidMessageId(PublishResponse sent)
    {
        ArgumentNullException.ThrowIfNull(sent);
        Ensure(FullMatch(UuidPattern, sent.MessageId), $"the publish answered MessageId {Py.Repr(sent.MessageId)}, not a UUID");
        return sent.MessageId;
    }

    /// <summary>
    /// <see cref="Subscribe"/>, asserting the answered ARN is the topic's plus 36 characters of a UUID.
    /// </summary>
    public static async Task<string> SubscribeUuid(
        FidelityContext ctx, string topicArn, string queueArn, Dictionary<string, string>? attributes = null)
    {
        var sub = await Subscribe(ctx, topicArn, queueArn, attributes);
        Ensure(FullMatch($"{Regex.Escape(topicArn)}:[0-9a-f-]{{36}}", sub),
            $"an SQS subscription ARN must be the topic ARN plus a UUID, got shape {Py.Repr(ArnHead(sub))}");
        return sub;
    }

    /// <summary>
    /// A queue only this topic may send to, asserting the shapes of its URL and ARN in the words of the
    /// checks that say <c>should</c>. Returns (url, arn).
    /// </summary>
    public static async Task<(string Url, string Arn)> QueueShouldBeNamed(FidelityContext ctx, string prefix, string tag, string topicArn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var name = FidelityContext.UniqueName(prefix);
        return await CheckedQueue(ctx, name, tag, topicArn,
            url => $"CreateQueue should return the URL of queue {Py.Repr(name)} in this account, got {Py.Repr(url)}",
            arn => $"the queue ARN should name queue {Py.Repr(name)} in this account and Region, got {Py.Repr(arn)}");
    }

    /// <summary><see cref="QueueShouldBeNamed"/> for an untagged queue, in the words of the checks that say <c>must</c>.</summary>
    public static async Task<(string Url, string Arn)> QueueMustBeNamed(FidelityContext ctx, string prefix, string topicArn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var name = FidelityContext.UniqueName(prefix);
        return await CheckedQueue(ctx, name, null, topicArn,
            url => $"CreateQueue must return the queue URL ending in /{ctx.Account}/{name}, got {Py.Repr(url)}",
            arn => $"QueueArn must name the queue {Py.Repr(name)} in this region and account, got {Py.Repr(arn)}");
    }

    private static async Task<(string Url, string Arn)> CheckedQueue(
        FidelityContext ctx, string name, string? tag, string topicArn, Func<string, string> badUrl, Func<string, string> badArn)
    {
        var sqs = ctx.Sqs;
        var request = new CreateQueueRequest { QueueName = name };
        if (tag is not null)
        {
            request.Tags = new() { ["sim2real"] = tag };
        }

        var url = (await sqs.CreateQueueAsync(request)).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        Ensure(FullMatch($"https?://[^/]+/{ctx.Account}/{Regex.Escape(name)}", url), badUrl(url));
        var arn = await QueueArn(ctx, url);
        Ensure(IsArnOf(ctx, "sqs", name, arn), badArn(arn));
        await AllowTopic(ctx, url, arn, topicArn);
        return (url, arn);
    }

    /// <summary>
    /// A FIFO queue only this topic may send to, named <paramref name="prefix"/> plus a unique suffix;
    /// its ARN is asserted to be the one its name gives. Returns (url, arn).
    /// </summary>
    public static async Task<(string Url, string Arn)> ReplayFifoQueue(FidelityContext ctx, string prefix, string tag, string topicArn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName(prefix) + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = tag },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        var arn = $"arn:aws:sqs:{ctx.Region}:{ctx.Account}:{name}";
        var read = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes ?? [];
        Ensure(read.GetValueOrDefault("QueueArn") == arn, $"queue ARN read back as {Py.Repr(read)}, expected {Py.Repr(arn)}");
        await AllowTopic(ctx, url, arn, topicArn);
        return (url, arn);
    }

    /// <summary>Read every 2 s until <c>done(value)</c>; fails with the last value once <paramref name="seconds"/> pass.</summary>
    public static async Task<T> ReadUntilDone<T>(Func<Task<T>> read, Func<T, bool> done, int seconds, string what)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(done);
        var clock = FidelityTime.StartNew();
        var value = await read();
        while (!done(value))
        {
            if (Past(clock, seconds))
            {
                throw Fail($"{what}: still {Py.Repr(value)} after {seconds}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            value = await read();
        }

        return value;
    }

    /// <summary>The form of an archive or envelope timestamp: UTC with milliseconds.</summary>
    public const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    /// <summary>Whether <c>datetime.strptime(text, "%Y-%m-%dT%H:%M:%S.%fZ")</c> reads <paramref name="text"/>, and the UTC instant it names.</summary>
    public static bool TryStamp(string text, out DateTimeOffset stamp) => DateTimeOffset.TryParseExact(
        text, ["yyyy-M-d'T'H:m:s.FFFFFF'Z'"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out stamp);

    /// <summary>The archiving topic's <c>BeginningArchiveTime</c>, once it reports one, asserting its form.</summary>
    public static async Task<string> ArchiveStart(FidelityContext ctx, string topicArn)
    {
        var start = await ReadUntilDone(async () => (await TopicAttributes(ctx, topicArn)).GetValueOrDefault("BeginningArchiveTime"),
            v => !string.IsNullOrEmpty(v), 60, "BeginningArchiveTime of the archiving topic");
        Ensure(TryStamp(start!, out _), $"BeginningArchiveTime {Py.Repr(start)} is not a UTC timestamp with milliseconds");
        return start!;
    }

    /// <summary>The bodies one receive (long-polling <paramref name="waitSeconds"/>) returned, each deleted once read.</summary>
    public static async Task<List<string>> TakeBodies(FidelityContext ctx, string url, int waitSeconds = 1) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds)).Select(m => m.Body).ToList();

    /// <summary>
    /// Bodies read until <paramref name="wanted"/> arrives, and the seconds that took; fails past
    /// <c>max(10, min(90, time_left - 60))</c>.
    /// </summary>
    public static async Task<(double Latency, List<string> Seen)> BodiesUntil(FidelityContext ctx, string url, string wanted)
    {
        var clock = FidelityTime.StartNew();
        var cap = Within(ctx, 10.0, 90.0, 60.0);
        var seen = new List<string>();
        while (!seen.Contains(wanted))
        {
            if (Past(clock, cap))
            {
                throw Fail($"{Py.Repr(wanted)} never reached the queue; bodies seen: {Py.Repr(seen)}");
            }

            seen.AddRange(await TakeBodies(ctx, url));
        }

        return (clock.Elapsed.TotalSeconds, seen);
    }

    /// <summary>The queue's own visible, in-flight and delayed message counters.</summary>
    public static async Task<Dictionary<string, int>> QueueCounters(FidelityContext ctx, string url)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        List<string> names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible", "ApproximateNumberOfMessagesDelayed"];
        var attrs = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = names })).Attributes;
        return names.ToDictionary(n => n, n => int.Parse(attrs[n], CultureInfo.InvariantCulture));
    }

    /// <summary>Whether <c>json.loads(text) == json.loads(expected)</c>, for a <paramref name="text"/> that is there.</summary>
    public static bool SameJson(string? text, string expected) =>
        text is not null && System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(text), System.Text.Json.Nodes.JsonNode.Parse(expected));
}
