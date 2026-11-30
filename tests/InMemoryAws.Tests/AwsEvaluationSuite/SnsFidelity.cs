using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using BatchResultErrorEntry = Amazon.SimpleNotificationService.Model.BatchResultErrorEntry;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the SNS ports share: the checks' small helpers that every one of them writes again in its
/// own words (a cleanup that tolerates not-found, a topic, a queue only that topic may send to, a
/// subscription, one receive that deletes what it read, the queue's leftover counts), and the
/// Python <c>repr()</c> of PublishBatch's answer rows.
/// </summary>
public static partial class SnsFidelity
{
    /// <summary>The codes a deleted queue answers with.</summary>
    public static readonly string[] QueueGone = ["AWS.SimpleQueueService.NonExistentQueue", "QueueDoesNotExist"];

    /// <summary>A lowercase UUID, the form SNS gives a MessageId.</summary>
    public static readonly Regex LowercaseUuid = new("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$");

    /// <summary>A cleanup running <paramref name="undo"/>; only the resource's own not-found codes mean it is gone.</summary>
    public static Func<Task> Teardown(Func<Task> undo, params string[] notFound) => async () =>
    {
        var error = await FidelityContext.CaptureError(undo);
        if (error is not null && !notFound.Contains(error.Code))
        {
            throw error.Exception;
        }
    };

    /// <summary>
    /// (Error.Code, Error.Message) of the error <paramref name="fn"/> raises; an unexpected success
    /// fails the check, naming <paramref name="success"/> of what it returned.
    /// </summary>
    public static async Task<(string? Code, string? Message)> Refusal<T>(Func<Task<T>> fn, Func<T, string>? success = null)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is null)
        {
            throw Fail($"expected the call to be refused, but it succeeded: {(success is null ? result : success(result!))}");
        }

        return (error.Code, error.Message ?? "");
    }

    /// <summary>
    /// CreateTopic named <paramref name="prefix"/> plus a unique suffix (and <c>.fifo</c> with
    /// <c>FifoTopic</c> for <paramref name="fifo"/>), tagged <c>sim2real=<paramref name="tag"/></c>,
    /// and register its DeleteTopic (clearing an <c>ArchivePolicy</c> it was created with first);
    /// returns the ARN.
    /// </summary>
    public static async Task<string> CreateTopic(
        FidelityContext ctx, string prefix, string tag, bool fifo = false, Dictionary<string, string>? attributes = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName(prefix) + (fifo ? ".fifo" : "");
        var attrs = new Dictionary<string, string>(attributes ?? []);
        if (fifo)
        {
            attrs["FifoTopic"] = "true";
        }

        var arn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Attributes = attrs, Tags = [new() { Key = "sim2real", Value = tag }],
        })).TopicArn;
        ctx.OnCleanup(async () =>
        {
            // A topic archiving messages can't be deleted until its archive policy is cleared.
            if (attrs.ContainsKey("ArchivePolicy"))
            {
                await Teardown(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
                {
                    TopicArn = arn, AttributeName = "ArchivePolicy", AttributeValue = "{}",
                }), "NotFound")();
            }

            await Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound")();
        });
        return arn;
    }

    /// <summary>
    /// A queue named <paramref name="prefix"/> plus a unique suffix (and <c>.fifo</c> with
    /// <c>FifoQueue</c> for <paramref name="fifo"/>), tagged <c>sim2real=<paramref name="tag"/></c>,
    /// with its DeleteQueue registered; when <paramref name="topicArn"/> is given, its policy lets
    /// <c>sns.amazonaws.com</c> send only for that topic. Returns (url, arn).
    /// </summary>
    public static async Task<(string Url, string Arn)> CreateQueue(
        FidelityContext ctx, string prefix, string tag, string? topicArn = null, bool fifo = false,
        Dictionary<string, string>? attributes = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName(prefix) + (fifo ? ".fifo" : "");
        var attrs = new Dictionary<string, string>(attributes ?? []);
        if (fifo)
        {
            attrs["FifoQueue"] = "true";
        }

        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = attrs, Tags = new() { ["sim2real"] = tag },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), QueueGone));
        var arn = await QueueArn(ctx, url);
        if (topicArn is not null)
        {
            await AllowTopic(ctx, url, arn, topicArn);
        }

        return (url, arn);
    }

    /// <summary>The queue's <c>QueueArn</c> attribute.</summary>
    public static async Task<string> QueueArn(FidelityContext ctx, string url)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] }))
            .Attributes["QueueArn"];
    }

    /// <summary>
    /// <see cref="CreateQueue"/> whose policy names every topic in <paramref name="topicArns"/> (a list
    /// for <c>aws:SourceArn</c>) as the only senders. Returns (url, arn).
    /// </summary>
    public static async Task<(string Url, string Arn)> CreateQueueForTopics(
        FidelityContext ctx, string prefix, string tag, IEnumerable<string> topicArns, bool fifo = false)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var (url, arn) = await CreateQueue(ctx, prefix, tag, fifo: fifo);
        var statement = new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "sns.amazonaws.com" },
            ["Action"] = "sqs:SendMessage",
            ["Resource"] = arn,
            ["Condition"] = new JsonObject
            {
                ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = new JsonArray(topicArns.Select(t => (JsonNode?)t).ToArray()) },
            },
        };
        await ctx.Sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new() { ["Policy"] = new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(statement) }.ToJsonString() },
        });
        return (url, arn);
    }

    /// <summary>The queue policy that lets <c>sns.amazonaws.com</c> send to the queue for this topic only.</summary>
    public static string TopicOnlyPolicy(string queueArn, string topicArn, string? sid = null)
    {
        var statement = new JsonObject();
        if (sid is not null)
        {
            statement["Sid"] = sid;
        }

        statement["Effect"] = "Allow";
        statement["Principal"] = new JsonObject { ["Service"] = "sns.amazonaws.com" };
        statement["Action"] = "sqs:SendMessage";
        statement["Resource"] = queueArn;
        statement["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = topicArn } };
        return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(statement) }.ToJsonString();
    }

    /// <summary>Set <see cref="TopicOnlyPolicy"/> on the queue.</summary>
    public static async Task AllowTopic(FidelityContext ctx, string url, string queueArn, string topicArn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        await ctx.Sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url, Attributes = new() { ["Policy"] = TopicOnlyPolicy(queueArn, topicArn) },
        });
    }

    /// <summary>Subscribe the queue (<c>ReturnSubscriptionArn</c>) and register its Unsubscribe; returns the subscription ARN.</summary>
    public static async Task<string> Subscribe(
        FidelityContext ctx, string topicArn, string queueArn, Dictionary<string, string>? attributes = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sns = ctx.Sns;
        var request = new SubscribeRequest { TopicArn = topicArn, Protocol = "sqs", Endpoint = queueArn, ReturnSubscriptionArn = true };
        if (attributes is not null)
        {
            request.Attributes = attributes;
        }

        var sub = (await sns.SubscribeAsync(request)).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = sub }), "NotFound"));
        return sub;
    }

    /// <summary>A new queue only this topic may send to, subscribed to it (envelope delivery); returns its URL.</summary>
    public static async Task<string> SubscribedQueue(FidelityContext ctx, string topicArn, string prefix, string tag)
    {
        var (url, arn) = await CreateQueue(ctx, prefix, tag, topicArn);
        await Subscribe(ctx, topicArn, arn);
        return url;
    }

    /// <summary>
    /// One receive of up to ten messages, each deleted once read (with DeleteMessageBatch for
    /// <paramref name="batchDelete"/>, else one DeleteMessage each); returns the messages.
    /// </summary>
    public static async Task<List<Message>> ReceiveAndDelete(
        FidelityContext ctx, string url, int waitSeconds = 2, bool batchDelete = false, List<string>? messageAttributeNames = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sqs = ctx.Sqs;
        var request = new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = waitSeconds };
        if (messageAttributeNames is not null)
        {
            request.MessageAttributeNames = messageAttributeNames;
        }

        var messages = (await sqs.ReceiveMessageAsync(request)).Messages ?? [];
        if (batchDelete)
        {
            if (messages.Count > 0)
            {
                await sqs.DeleteMessageBatchAsync(new DeleteMessageBatchRequest
                {
                    QueueUrl = url,
                    Entries = messages.Select((m, i) => new DeleteMessageBatchRequestEntry
                    {
                        Id = i.ToString(System.Globalization.CultureInfo.InvariantCulture), ReceiptHandle = m.ReceiptHandle,
                    }).ToList(),
                });
            }
        }
        else
        {
            foreach (var message in messages)
            {
                await sqs.DeleteMessageAsync(url, message.ReceiptHandle);
            }
        }

        return messages;
    }

    /// <summary>
    /// Every message received (and deleted), long-polling 5 s with every attribute, until
    /// <c>want(messages)</c> holds or <paramref name="timeoutS"/> seconds are up.
    /// </summary>
    public static async Task<List<Message>> ReceiveUntil(
        FidelityContext ctx, string url, Func<List<Message>, bool> want, double timeoutS = 120.0)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(want);
        var sqs = ctx.Sqs;
        var seen = new List<Message>();
        var deadline = FidelityTime.StartNew();
        while (!want(seen) && deadline.Elapsed < TimeSpan.FromSeconds(timeoutS))
        {
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5,
                MessageAttributeNames = ["All"], MessageSystemAttributeNames = ["All"],
            });
            foreach (var msg in resp.Messages ?? [])
            {
                seen.Add(msg);
                await sqs.DeleteMessageAsync(url, msg.ReceiptHandle);
            }
        }

        return seen;
    }

    /// <summary>
    /// The filter-policy checks' <c>_deliveries</c>: for each (marker, filter policy, publish) case a
    /// topic, a raw subscription with that policy in <paramref name="scope"/>, and one publish (its
    /// <c>TopicArn</c> is filled in). Returns the bodies each case's queue received. The
    /// <paramref name="positives"/> are awaited first; their slowest arrival bounds how long a withheld
    /// case is then watched (three times it, at least 15 s, at most 120 s).
    /// </summary>
    public static async Task<Dictionary<string, List<string>>> FilterDeliveries(
        FidelityContext ctx, string tag, string scope, IReadOnlyList<(string Marker, JsonNode Policy, PublishRequest Publish)> cases,
        IReadOnlySet<string> positives)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(positives);
        var queues = new Dictionary<string, (string Topic, string Url, PublishRequest Publish)>();
        foreach (var (marker, policy, publish) in cases)
        {
            var topic = await CreateTopic(ctx, "sim2real-behav-sns-filt-", tag);
            var (url, arn) = await CreateQueueForTopics(ctx, "sim2real-behav-sns-filt-q-", tag, [topic]);
            await Subscribe(ctx, topic, arn, new()
            {
                ["RawMessageDelivery"] = "true", ["FilterPolicyScope"] = scope, ["FilterPolicy"] = policy.ToJsonString(),
            });
            queues[marker] = (topic, url, publish);
        }

        var started = FidelityTime.StartNew();
        foreach (var (topic, _, publish) in queues.Values)
        {
            publish.TopicArn = topic;
            await ctx.Sns.PublishAsync(publish);
        }

        var got = new Dictionary<string, List<string>>();
        foreach (var m in positives)
        {
            got[m] = (await ReceiveUntil(ctx, queues[m].Url, seen => seen.Count > 0)).Select(x => x.Body).ToList();
        }

        if (!got.Values.All(v => v.Count > 0))
        {
            // A positive never arrived: nothing bounds a negative.
            return queues.Keys.ToDictionary(m => m, m => got.GetValueOrDefault(m) ?? []);
        }

        var window = Math.Min(120.0, Math.Max(15.0, 3 * started.Elapsed.TotalSeconds));
        foreach (var (marker, (_, url, _)) in queues)
        {
            if (!got.ContainsKey(marker))
            {
                got[marker] = (await ReceiveUntil(ctx, url, _ => false, timeoutS: window)).Select(x => x.Body).ToList();
            }
        }

        return got;
    }

    /// <summary><see cref="ReceiveAndDelete"/>, each body parsed as the SNS envelope it is.</summary>
    public static async Task<List<JsonObject>> Envelopes(FidelityContext ctx, string url, int waitSeconds = 2) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds)).Select(m => JsonNode.Parse(m.Body)!.AsObject()).ToList();

    /// <summary>A string member of an envelope, or <see langword="null"/>: Python's <c>envelope.get(key)</c>.</summary>
    public static string? Get(JsonObject envelope, string key)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return envelope[key] is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
    }

    /// <summary>
    /// The queue's (ApproximateNumberOfMessages, ApproximateNumberOfMessagesNotVisible), re-read up
    /// to ten times, sleeping 2, 3, ... seconds, until both are <c>"0"</c>; the last pair read.
    /// </summary>
    public static async Task<(string Visible, string NotVisible)> Backlog(FidelityContext ctx, string url)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        (string, string) pair = default;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var attrs = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
            })).Attributes;
            pair = (attrs["ApproximateNumberOfMessages"], attrs["ApproximateNumberOfMessagesNotVisible"]);
            if (pair == ("0", "0"))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2 + attempt));
        }

        return pair;
    }

    /// <summary>A Failed row as boto3 hands it back: <c>{'Id', 'Code', 'Message', 'SenderFault'}</c>.</summary>
    public static Dictionary<string, object?> Row(BatchResultErrorEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var row = new Dictionary<string, object?> { ["Id"] = entry.Id, ["Code"] = entry.Code };
        if (entry.Message is not null)
        {
            row["Message"] = entry.Message;
        }

        row["SenderFault"] = entry.SenderFault;
        return row;
    }

    /// <summary>The row the checks expect for a refused entry: a sender fault.</summary>
    public static Dictionary<string, object?> Row(string id, string code, string message) =>
        new() { ["Id"] = id, ["Code"] = code, ["Message"] = message, ["SenderFault"] = true };

    /// <summary>PublishBatch's Failed list as boto3 hands it back (empty when absent).</summary>
    public static List<Dictionary<string, object?>> Rows(IEnumerable<BatchResultErrorEntry>? failed) =>
        (failed ?? []).Select(Row).ToList();

    /// <summary>PublishBatch's Successful list as boto3 hands it back (empty when absent).</summary>
    public static List<Dictionary<string, object?>> Rows(IEnumerable<PublishBatchResultEntry>? successful) =>
        (successful ?? []).Select(e =>
        {
            var row = new Dictionary<string, object?> { ["Id"] = e.Id, ["MessageId"] = e.MessageId };
            if (e.SequenceNumber is not null)
            {
                row["SequenceNumber"] = e.SequenceNumber;
            }

            return row;
        }).ToList();
}
