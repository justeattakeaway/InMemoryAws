using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// Topics, queues and subscriptions the checks create under a name of their own choosing and hold to
/// a documented form (<c>re.fullmatch</c> on each ARN and URL, in the check's own words).
/// </summary>
public static class SnsShapedResources
{
    /// <summary>A lowercase uuid, as a pattern.</summary>
    public const string UuidPattern = "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}";

    /// <summary><c>assert re.fullmatch(pattern, value), message</c>.</summary>
    public static void EnsureFullMatch(string pattern, string? value, string message) =>
        Ensure(value is not null && Regex.IsMatch(value, $@"\A(?:{pattern})\z"), message);

    /// <summary>The pattern of an ARN in the check's region and account.</summary>
    public static string ArnPattern(FidelityContext ctx, string service, string name, string partition = "arn:[^:]+")
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return $"{partition}:{service}:{Regex.Escape(ctx.Region)}:{ctx.Account}:{Regex.Escape(name)}";
    }

    /// <summary>The pattern of a QueueUrl ending in the account and the queue's name.</summary>
    public static string QueueUrlPattern(FidelityContext ctx, string name)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return $"https?://[^/]+/{ctx.Account}/{Regex.Escape(name)}";
    }

    /// <summary><c>max(floor, min(cap, ctx.time_left() - reserve))</c> seconds: the wait of a check that knows its budget.</summary>
    public static double BoundedWait(FidelityContext ctx, double floor, double cap, double reserve)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Math.Max(floor, Math.Min(cap, ctx.TimeLeftSeconds - reserve));
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the refusal <paramref name="fn"/> raises; an accepted call fails
    /// with <paramref name="accepted"/> and what it returned.
    /// </summary>
    public static async Task<(string? Code, string? Message)> RefusedOr<T>(string accepted, Func<Task<T>> fn)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        return error is null ? throw Fail($"{accepted}: {result}") : (error.Code, error.Message ?? "");
    }

    /// <summary>
    /// CreateTopic named exactly <paramref name="name"/>, tagged <c>sim2real=<paramref name="tag"/></c>,
    /// with its DeleteTopic registered; only the <paramref name="gone"/> codes count as already deleted.
    /// </summary>
    public static async Task<string> TopicNamed(
        FidelityContext ctx, string name, string tag, Dictionary<string, string>? attributes = null, string[]? gone = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sns = ctx.Sns;
        var arn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Attributes = attributes, Tags = [new() { Key = "sim2real", Value = tag }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), gone ?? ["NotFound"]));
        return arn;
    }

    /// <summary>
    /// CreateQueue named exactly <paramref name="name"/>, tagged <c>sim2real=<paramref name="tag"/></c>,
    /// with its DeleteQueue registered; its URL and ARN are held to their forms, failing with
    /// <paramref name="urlMessage"/> and <paramref name="arnMessage"/>. Returns (url, arn).
    /// </summary>
    public static async Task<(string Url, string Arn)> QueueNamed(
        FidelityContext ctx, string name, string tag, Dictionary<string, string>? attributes = null, string[]? gone = null,
        Func<string, string>? urlMessage = null, Func<string, string>? arnMessage = null, string partition = "arn:[^:]+")
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = attributes, Tags = new() { ["sim2real"] = tag },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), gone ?? QueueGone));
        if (urlMessage is not null)
        {
            EnsureFullMatch(QueueUrlPattern(ctx, name), url, urlMessage(url));
        }

        var arn = await QueueArn(ctx, url);
        if (arnMessage is not null)
        {
            EnsureFullMatch(ArnPattern(ctx, "sqs", name, partition), arn, arnMessage(arn));
        }

        return (url, arn);
    }

    /// <summary>A Subscribe of the queue with raw delivery and <paramref name="extra"/> attributes.</summary>
    public static SubscribeRequest RawSubscribe(string topicArn, string queueArn, params (string Name, string Value)[] extra)
    {
        ArgumentNullException.ThrowIfNull(extra);
        var attributes = new Dictionary<string, string> { ["RawMessageDelivery"] = "true" };
        foreach (var (name, value) in extra)
        {
            attributes[name] = value;
        }

        return new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = queueArn, Attributes = attributes, ReturnSubscriptionArn = true,
        };
    }

    /// <summary>The subscription's attributes.</summary>
    public static async Task<Dictionary<string, string>> SubscriptionAttributes(FidelityContext ctx, string subscriptionArn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return (await ctx.Sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = subscriptionArn }))
            .Attributes ?? [];
    }

    /// <summary>The topic's attributes.</summary>
    public static async Task<Dictionary<string, string>> TopicAttributes(FidelityContext ctx, string topicArn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return (await ctx.Sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topicArn })).Attributes ?? [];
    }
}
