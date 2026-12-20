using System.Text.RegularExpressions;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What several <c>sns__sqs</c> checks of v1.0.4 share: a queue under an exact name whose ARN is
/// checked for its form, the budget <c>max(floor, min(cap, (ctx.time_left() or 900) - reserve))</c>,
/// and the topic's listed subscription endpoints.
/// </summary>
public static partial class SnsFidelity
{
    /// <summary><c>ctx.time_left() or 900.0</c>: the time left, or 900 s once it is spent.</summary>
    public static double TimeLeftOr900(FidelityContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var left = ctx.TimeLeftSeconds;
        return left > 0 ? left : 900.0;
    }

    /// <summary><c>max(floor, min(cap, (ctx.time_left() or 900.0) - reserve))</c> seconds.</summary>
    public static TimeSpan Budget(FidelityContext ctx, double floor, double cap, double reserve) =>
        TimeSpan.FromSeconds(Math.Max(floor, Math.Min(cap, TimeLeftOr900(ctx) - reserve)));

    /// <summary>
    /// CreateQueue named exactly <paramref name="name"/> (FIFO when <paramref name="fifo"/>), tagged
    /// <c>sim2real=<paramref name="tag"/></c>, with its DeleteQueue registered; asserts the QueueArn's
    /// form. Returns (url, arn).
    /// </summary>
    public static async Task<(string Url, string Arn)> NamedQueue(FidelityContext ctx, string name, string tag, bool fifo = false)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = fifo ? new() { ["FifoQueue"] = "true" } : [], Tags = new() { ["sim2real"] = tag },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        var arn = await QueueArn(ctx, url);
        Ensure(Regex.IsMatch(arn, $"^arn:aws[-a-z]*:sqs:{Regex.Escape(ctx.Region)}:{ctx.Account}:{Regex.Escape(name)}$"),
            $"QueueArn for {Py.Repr(name)} has an unexpected form: {Py.Repr(arn)}");
        return (url, arn);
    }

    /// <summary>Asserts a TopicArn names the topic in the check's region and account.</summary>
    public static void EnsureTopicArn(FidelityContext ctx, string topicArn, string topicName)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        Ensure(Regex.IsMatch(topicArn, $"^arn:aws[-a-z]*:sns:{Regex.Escape(ctx.Region)}:{ctx.Account}:{Regex.Escape(topicName)}$"),
            $"TopicArn has an unexpected form: {Py.Repr(topicArn)}");
    }

    /// <summary>Asserts a SubscriptionArn is the topic ARN plus a lowercase uuid.</summary>
    public static void EnsureSubscriptionArn(string topicArn, string subscriptionArn) =>
        Ensure(Regex.IsMatch(subscriptionArn, $"^{Regex.Escape(topicArn)}:[0-9a-f]{{8}}(-[0-9a-f]{{4}}){{3}}-[0-9a-f]{{12}}$"),
            $"SubscriptionArn has an unexpected form: {Py.Repr(subscriptionArn)}");

    /// <summary>The endpoints ListSubscriptionsByTopic lists, paginated.</summary>
    public static async Task<HashSet<string>> TopicEndpoints(FidelityContext ctx, string topicArn) =>
        (await ByTopic(ctx, topicArn)).Select(s => s.Endpoint).ToHashSet();

    /// <summary>
    /// Run <paramref name="call"/> with <paramref name="header"/> sent as SNS requests'
    /// <c>X-Amzn-Trace-Id</c> header (botocore's <c>before-sign.sns.Publish</c> handler, registered
    /// for the one call).
    /// </summary>
    public static async Task<T> WithTraceHeader<T>(FidelityContext ctx, string header, Func<Task<T>> call)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(call);
        var sns = ctx.Sns;
        void AddHeader(object sender, Amazon.Runtime.RequestEventArgs e)
        {
            if (e is Amazon.Runtime.WebServiceRequestEventArgs request && request.Request is Amazon.SimpleNotificationService.Model.PublishRequest)
            {
                request.Headers["X-Amzn-Trace-Id"] = header;
            }
        }

        sns.BeforeRequestEvent += AddHeader;
        try
        {
            return await call();
        }
        finally
        {
            sns.BeforeRequestEvent -= AddHeader;
        }
    }

    /// <summary>Split <c>Key=Value;Key=Value</c> into a dict (the trace header's fields).</summary>
    public static Dictionary<string, string> TraceFields(string header)
    {
        ArgumentNullException.ThrowIfNull(header);
        var fields = new Dictionary<string, string>();
        foreach (var part in header.Split(';'))
        {
            var eq = part.IndexOf('=', StringComparison.Ordinal);
            if (eq >= 0)
            {
                fields[part[..eq]] = part[(eq + 1)..];
            }
        }

        return fields;
    }

    /// <summary><c>n</c> random bytes as lowercase hex: <c>os.urandom(n).hex()</c>.</summary>
    public static string RandomHex(int bytes) => Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(bytes));
}
