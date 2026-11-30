// Translated from behavioral/sns__sqs/check_publish_batch_total_bounded_by_a_raised_topic_maximum_message_size_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.publish-batch-total-bounded-by-a-raised-topic-maximum-message-size-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishBatchTotalBoundedByARaisedTopicMaximumMessageSizeRejected
{
    private const string Check = "publish-batch-total-bounded-by-a-raised-topic-maximum-message-size-rejected";
    private const int TopicMax = 524288;
    private const int DefaultMax = 262144;

    /// <summary>
    /// On a topic whose MaximumMessageSize is 524288, PublishBatch accepts entries totalling
    /// exactly 524288 bytes (one above 256 KiB) and delivers each intact, and refuses 524289 bytes
    /// with BatchRequestTooLong while delivering none of that batch.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.publish-batch-total-bounded-by-a-raised-topic-maximum-message-size-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-sns-bigbatch-");

        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Attributes = new() { ["MaximumMessageSize"] = TopicMax.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }), "NotFound"));
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), QueueGone));
        var queueArn = await QueueArn(ctx, url);
        await AllowTopic(ctx, url, queueArn, topic);
        var sub = await Subscribe(ctx, topic, queueArn, new() { ["RawMessageDelivery"] = "true" });
        await WaitSubscribed(sns, sub);

        // Three entries: 300000 bytes (above the default per-message cap) plus two that fill the topic cap.
        const int first = 300000;
        const int rest = TopicMax - first;
        string[] over = [Padded($"{name}-x0-", first), Padded($"{name}-x1-", rest / 2), Padded($"{name}-x2-", rest - rest / 2 + 1)];
        string[] fits = [Padded($"{name}-k0-", first), Padded($"{name}-k1-", rest / 2), Padded($"{name}-k2-", rest - rest / 2)];
        var totals = (fits.Sum(Encoding.UTF8.GetByteCount), over.Sum(Encoding.UTF8.GetByteCount));
        Ensure(totals == (TopicMax, TopicMax + 1) && TopicMax > DefaultMax, $"batch totals were {Py.Repr(totals)}");

        var (overResp, error) = await FidelityContext.Capture(() => sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = topic, PublishBatchRequestEntries = over.Select((b, i) => new PublishBatchRequestEntry { Id = $"x{i}", Message = b }).ToList(),
        }));
        if (error is null)
        {
            throw Fail($"the batch should have been refused but returned {Py.Repr(Rows(overResp!.Successful))}");
        }

        var got = (error.Code, error.Message);
        Ensure(got == ("BatchRequestTooLong", "The length of all the messages put together is more than the limit."),
            $"a batch totalling {TopicMax + 1} bytes on a topic capped at {TopicMax} must be refused BatchRequestTooLong, got {Py.Repr(got)}");

        var resp = await sns.PublishBatchAsync(new PublishBatchRequest
        {
            TopicArn = topic, PublishBatchRequestEntries = fits.Select((b, i) => new PublishBatchRequestEntry { Id = $"k{i}", Message = b }).ToList(),
        });
        var okIds = (resp.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(okIds.SequenceEqual(["k0", "k1", "k2"]) && (resp.Failed ?? []).Count == 0,
            $"a batch totalling exactly {TopicMax} bytes must succeed for every entry; Successful ids {Py.Repr(okIds)}, Failed {Py.Repr(Rows(resp.Failed))}");
        var shapes = resp.Successful!.Select(e => LowercaseUuid.IsMatch(e.MessageId ?? "")).ToList();
        Ensure(shapes.SequenceEqual([true, true, true]), $"every accepted entry must carry a UUID-shaped MessageId; shape matches {Py.Repr(shapes)}");

        var wanted = fits.ToHashSet();
        var arrived = new HashSet<string>();
        var strays = new List<string>();
        var start = FidelityTime.StartNew();
        while (!arrived.SetEquals(wanted))
        {
            foreach (var body in await Take(ctx, url))
            {
                if (wanted.Contains(body))
                {
                    arrived.Add(body);
                }
                else
                {
                    strays.Add(body);
                }
            }

            if (!arrived.SetEquals(wanted) && start.Elapsed.TotalSeconds > 120.0)
            {
                throw Fail($"{wanted.Except(arrived).Count()} of the accepted entries never arrived intact in 120s; " +
                    $"arrived sizes {Py.Repr(arrived.Select(b => b.Length).Order().ToList())}");
            }
        }

        var latency = start.Elapsed.TotalSeconds;
        var window = Math.Max(10.0, 3 * latency);
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(window))
        {
            strays.AddRange((await Take(ctx, url)).Where(b => !wanted.Contains(b)));
        }

        var refusedHeads = strays.Where(b => b.StartsWith($"{name}-x", StringComparison.Ordinal)).Select(b => b[..(name.Length + 4)]).ToList();
        Ensure(strays.Count == 0,
            $"nothing of the refused batch may be delivered; within {window:F0}s the queue got " +
            $"{strays.Count} other bodies, {refusedHeads.Count} from the refused batch");
        var counts = await Queued(ctx, url);
        Ensure(counts == ("0", "0"),
            "once the accepted entries are consumed the queue must hold nothing, so no duplicate " +
            $"and no refused entry is waiting; it reports {{'ApproximateNumberOfMessages': {Py.Repr(counts.Item1)}, " +
            $"'ApproximateNumberOfMessagesNotVisible': {Py.Repr(counts.Item2)}}}");
    }

    /// <summary>An ASCII string of exactly <paramref name="size"/> bytes beginning with <paramref name="head"/>.</summary>
    private static string Padded(string head, int size) => (head + new string('.', size))[..size];

    /// <summary>Poll until the queue subscription is no longer pending confirmation.</summary>
    private static async Task WaitSubscribed(Amazon.SimpleNotificationService.AmazonSimpleNotificationServiceClient sns, string sub, double budgetS = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var pending = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes
                .GetValueOrDefault("PendingConfirmation");
            if (pending == "false")
            {
                return;
            }

            Ensure(deadline.Elapsed.TotalSeconds <= budgetS, $"the queue subscription stayed PendingConfirmation={Py.Repr(pending)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }

    /// <summary>One long-poll receive; each body is deleted and returned.</summary>
    private static async Task<List<string>> Take(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 2)).Select(m => m.Body).ToList();

    /// <summary>The queue's own count of messages waiting and messages received but not yet deleted.</summary>
    private static async Task<(string?, string?)> Queued(FidelityContext ctx, string url)
    {
        var attrs = (await ctx.Sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url, AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes;
        return (attrs.GetValueOrDefault("ApproximateNumberOfMessages"), attrs.GetValueOrDefault("ApproximateNumberOfMessagesNotVisible"));
    }
}
