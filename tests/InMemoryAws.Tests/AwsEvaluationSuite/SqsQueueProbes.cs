using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the SQS ports added with the v1.0.5 checks share: creating a tagged queue with its cleanup,
/// one receive, the form of a queue URL, ARN, MessageId or receipt handle, and waits held under the
/// check's remaining budget.
/// </summary>
public static class SqsQueueProbes
{
    /// <summary>The code a deleted queue answers with.</summary>
    public const string Gone = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>A lower-case UUID, as a pattern.</summary>
    public const string Uuid = "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}";

    /// <summary>CreateQueue tagged with <paramref name="check"/>, its delete registered at once; the queue's URL.</summary>
    public static async Task<string> Create(
        FidelityContext ctx, AmazonSQSClient sqs, string name, string check, Dictionary<string, string>? attributes = null)
    {
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = attributes, Tags = new() { ["sim2real"] = check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), Gone));
        return url;
    }

    /// <summary>One ReceiveMessage; an argument left out is not sent.</summary>
    public static async Task<List<Message>> Receive(
        AmazonSQSClient sqs, string url, int? max = null, int? wait = null, int? visibility = null,
        List<string>? attributes = null, List<string>? system = null, string? attempt = null) =>
        (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = max, WaitTimeSeconds = wait, VisibilityTimeout = visibility,
            MessageAttributeNames = attributes, MessageSystemAttributeNames = system, ReceiveRequestAttemptId = attempt,
        })).Messages ?? [];

    public static Task Delete(AmazonSQSClient sqs, string url, Message message) =>
        sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = message.ReceiptHandle });

    /// <summary>The queue attributes <paramref name="names"/>, as GetQueueAttributes answers them.</summary>
    public static async Task<Dictionary<string, string>> Attributes(AmazonSQSClient sqs, string url, params string[] names) =>
        (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = [.. names] })).Attributes ?? [];

    public static Task SetAttribute(AmazonSQSClient sqs, string url, string name, string value) =>
        sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { [name] = value } });

    /// <summary><c>re.fullmatch(pattern, value)</c>.</summary>
    public static bool FullMatch(string pattern, string? value) =>
        value is not null && Regex.IsMatch(value, $@"\A(?:{pattern})\z", RegexOptions.CultureInvariant);

    /// <summary>
    /// The runner's <c>ctx.published_url_mismatch(url, path=rf"/{ctx.account}/{re.escape(name)}")</c>:
    /// the URL's shape, and a run of its whole path segments naming the account and the queue.
    /// </summary>
    public static string? PublishedQueueUrlMismatch(FidelityContext ctx, string url, string name)
    {
        if (FidelityContext.PublishedUrlMismatch(url) is { } shape)
        {
            return shape;
        }

        var path = new Uri(url).AbsolutePath;
        return $"{path}/".Contains($"/{ctx.Account}/{name}/", StringComparison.Ordinal)
            ? null
            : $"the published endpoint's path '{path}' has no run of whole segments matching '/{ctx.Account}/{name}'";
    }

    /// <summary><c>_url_ok</c>: <paramref name="url"/> when it is the queue URL AWS documents for <paramref name="name"/> in this account.</summary>
    public static string UrlOk(FidelityContext ctx, string? url, string name)
    {
        Ensure(FullMatch($@"https?://[^/\s]+/{ctx.Account}/{Regex.Escape(name)}", url),
            $"the queue URL for '{name}' has an unexpected form '{url}'");
        return url!;
    }

    /// <summary><c>_arn_ok</c>: <paramref name="arn"/> when it is the QueueArn of <paramref name="name"/> in this Region and account.</summary>
    public static string ArnOk(FidelityContext ctx, string? arn, string name)
    {
        Ensure(FullMatch($"arn:[^:]+:sqs:{Regex.Escape(ctx.Region)}:{ctx.Account}:{Regex.Escape(name)}", arn),
            $"the QueueArn for '{name}' has an unexpected form '{arn}'");
        return arn!;
    }

    /// <summary><c>_id_ok</c>: <paramref name="messageId"/> when it is a MessageId, a non-empty token of at most 100 characters.</summary>
    public static string IdOk(string? messageId)
    {
        Ensure(FullMatch("[0-9A-Za-z-]{1,100}", messageId), $"unexpected MessageId '{messageId}'");
        return messageId!;
    }

    /// <summary><c>_handle_ok</c>: <paramref name="handle"/> when it is a receipt handle, a non-empty string of at most 1,024 characters.</summary>
    public static string HandleOk(string? handle)
    {
        Ensure(IsHandle(handle) && !string.IsNullOrWhiteSpace(handle), $"unexpected receipt handle of length {handle?.Length}");
        return handle!;
    }

    /// <summary>Whether <paramref name="handle"/> is a string of 1 to 1024 characters.</summary>
    public static bool IsHandle([NotNullWhen(true)] string? handle) => handle is { Length: > 0 and <= 1024 };

    /// <summary><c>_message_id</c>: a MessageId as documented, a non-empty string of at most 100 characters.</summary>
    public static string MessageId(string? value, string what)
    {
        Ensure(value is { Length: > 0 and <= 100 }, $"{what} had MessageId '{value}'");
        return value;
    }

    /// <summary><c>_one</c>: the only message of a receive.</summary>
    public static Message One(List<Message> messages, string what)
    {
        Ensure(messages.Count == 1, $"{what} returned {messages.Count} message(s): {Bodies(messages)}");
        return messages[0];
    }

    /// <summary>The refusal of a ReceiveRequestAttemptId that can't be retried.</summary>
    public static (string? Code, string Message) AttemptRefused(string attempt) =>
        ("InvalidParameterValue",
            $"Value {attempt} for parameter receiveRequestDeduplicationId is invalid. " +
            "Reason: receiveRequestDeduplicationId is invalid.");

    /// <summary>The message's ApproximateReceiveCount.</summary>
    public static int Count(Message message) => Int(message.Attributes["ApproximateReceiveCount"]);

    public static int Int(string value) => int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);

    /// <summary><c>repr()</c> of the messages' bodies.</summary>
    public static string Bodies(IEnumerable<Message> messages) => SqsFidelity.Repr(messages.Select(m => m.Body));

    /// <summary><c>sorted(items)!r</c>.</summary>
    public static string Sorted(IEnumerable<string> items) => SqsFidelity.Repr(items.Order(StringComparer.Ordinal));

    /// <summary><c>max(floor, min(cap, ctx.time_left() - margin))</c>, in seconds.</summary>
    public static double Budget(FidelityContext ctx, double floor, double cap, double margin) =>
        Math.Max(floor, Math.Min(cap, ctx.TimeLeftSeconds - margin));

    /// <summary><c>_until_usable</c>: a new queue may answer as nonexistent for a moment; read it until it is served (bounded).</summary>
    public static async Task UntilUsable(AmazonSQSClient sqs, string url)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => Attributes(sqs, url, "QueueArn"));
            if (error is null)
            {
                return;
            }

            if (error.Code != Gone || attempt == 7)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0, 0.25 * Math.Pow(2, attempt))));
        }
    }

    /// <summary>
    /// Receive and delete, handing each message to <paramref name="keep"/>, until every body in
    /// <paramref name="expected"/> is in <paramref name="seen"/> and the queue counts read 0; fail
    /// after <paramref name="budgetS"/> seconds.
    /// </summary>
    public static async Task DrainToZero(
        AmazonSQSClient sqs, string url, HashSet<string> expected, IReadOnlyCollection<string> seen, Action<Message> keep,
        double budgetS, List<string>? attributes = null, List<string>? system = null)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            foreach (var m in await Receive(sqs, url, max: 10, wait: 1, attributes: attributes, system: system))
            {
                keep(m);
                await Delete(sqs, url, m);
            }

            if (expected.IsSubsetOf(seen) && await SqsFidelity.Counts(sqs, url) == ("0", "0"))
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"after {budgetS}s the queue had yielded {Sorted(seen)}; expected {Sorted(expected)} and empty counts");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary><c>_until</c>: poll <paramref name="probe"/> until it holds; fail naming <paramref name="what"/> when time runs out.</summary>
    public static async Task Until(FidelityContext ctx, string what, Func<Task<bool>> probe, double capS = 90.0)
    {
        var cap = Budget(ctx, 5.0, capS, 30.0);
        var clock = FidelityTime.StartNew();
        var pause = 1.0;
        while (!await probe())
        {
            if (clock.Elapsed.TotalSeconds > cap)
            {
                throw Fail($"gave up after {cap:0}s waiting for {what}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 8.0);
        }
    }
}

/// <summary>
/// A message attribute as the Python checks write it, a dict: each request gets its own SDK value
/// from it, since that carries streams, and <see cref="View"/> compares what came back with it.
/// </summary>
public sealed record SqsAttributeDict(
    string? DataType, string? StringValue = null, byte[]? BinaryValue = null,
    IReadOnlyList<string>? StringListValues = null, IReadOnlyList<byte[]>? BinaryListValues = null)
{
    public MessageAttributeValue ToMessageAttribute() => new()
    {
        DataType = DataType, StringValue = StringValue, BinaryValue = Stream(BinaryValue),
        StringListValues = StringListValues?.ToList(), BinaryListValues = BinaryListValues?.Select(b => Stream(b)!).ToList(),
    };

    public MessageSystemAttributeValue ToSystemAttribute() => new()
    {
        DataType = DataType, StringValue = StringValue, BinaryValue = Stream(BinaryValue),
        StringListValues = StringListValues?.ToList(), BinaryListValues = BinaryListValues?.Select(b => Stream(b)!).ToList(),
    };

    /// <summary>The dict boto3 would hand back for <paramref name="value"/>; empty when it is absent.</summary>
    public static Dictionary<string, object?> View(MessageAttributeValue? value)
    {
        Dictionary<string, object?> view = [];
        Add("DataType", value?.DataType);
        Add("StringValue", value?.StringValue);
        Add("BinaryValue", value?.BinaryValue?.ToArray());
        Add("StringListValues", value?.StringListValues is { Count: > 0 } strings ? strings : null);
        Add("BinaryListValues", value?.BinaryListValues is { Count: > 0 } binaries ? binaries.Select(b => b.ToArray()).ToList() : null);
        return view;

        void Add(string key, object? member)
        {
            if (member is not null)
            {
                view[key] = member;
            }
        }
    }

    public Dictionary<string, object?> View() => View(ToMessageAttribute());

    private static MemoryStream? Stream(byte[]? bytes) => bytes is null ? null : new MemoryStream(bytes);
}
