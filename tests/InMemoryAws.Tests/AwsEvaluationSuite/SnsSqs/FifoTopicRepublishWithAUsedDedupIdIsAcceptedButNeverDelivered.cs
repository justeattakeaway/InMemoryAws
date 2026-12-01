// Translated from behavioral/sns__sqs/check_fifo_topic_republish_with_a_used_dedup_id_is_accepted_but_never_delivered.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Numerics;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-republish-with-a-used-dedup-id-is-accepted-but-never-delivered</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicRepublishWithAUsedDedupIdIsAcceptedButNeverDelivered
{
    private const string Check = "fifo-topic-republish-with-a-used-dedup-id-is-accepted-but-never-delivered";

    /// <summary>
    /// A FIFO topic with topic-wide deduplication accepts republishes that reuse a delivered
    /// deduplication ID, in its group or another, yet the subscribed FIFO queue receives none of them.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-republish-with-a-used-dedup-id-is-accepted-but-never-delivered")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var topicArn = await CreateTopic(ctx, "sim2real-xsvc-dedup-", Check, fifo: true, attributes: new() { ["FifoThroughputScope"] = "Topic" });
        var (url, queueArn) = await CreateQueue(ctx, "sim2real-xsvc-dedup-", Check, topicArn, fifo: true);
        await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var n = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4));
        var (used, fresh, other) = ($"used-{n}", $"fresh-{n}", $"other-{n}");
        var (first, again, elsewhere) = ($"first-{n}", $"again-{n}", $"elsewhere-{n}");
        var (last, refund) = ($"last-{n}", $"refund-{n}");

        Task<PublishResponse> Publish(string body, string group, string dedup) =>
            sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = body, MessageGroupId = group, MessageDeduplicationId = dedup });

        var published = await Publish(first, "orders", used);
        var repeatSameGroup = await Publish(again, "orders", used);
        var repeatOtherGroup = await Publish(elsewhere, "refunds", used);
        var later = await Publish(last, "orders", fresh);
        await Publish(refund, "refunds", other);
        foreach (var (name, resp) in new[] { ("first publish", published), ("same group republish", repeatSameGroup), ("other group republish", repeatOtherGroup) })
        {
            Ensure(LowercaseUuid.IsMatch(resp.MessageId ?? ""), $"the {name} returned a MessageId that is not a UUID: {Py.Repr(resp.MessageId)}");
        }

        var seqs = new[] { published.SequenceNumber ?? "", later.SequenceNumber ?? "" };
        Ensure(seqs.All(s => s.Length > 0 && s.All(char.IsAsciiDigit)) &&
               BigInteger.Parse(seqs[0], System.Globalization.CultureInfo.InvariantCulture) < BigInteger.Parse(seqs[1], System.Globalization.CultureInfo.InvariantCulture),
            $"the orders group's SequenceNumbers are not increasing digit strings: {Py.Repr(seqs)}");

        // Each group is delivered in publish order, so a duplicate that got through would arrive
        // before the fresh message published after it in the same group.
        var got = await CollectThrough(ctx, url, [last, refund], 120);
        var byGroup = new Dictionary<string, List<(string, string)>>();
        foreach (var m in got)
        {
            var a = m.Attributes;
            if (!byGroup.TryGetValue(a["MessageGroupId"], out var entries))
            {
                byGroup[a["MessageGroupId"]] = entries = [];
            }

            entries.Add((m.Body, a["MessageDeduplicationId"]));
        }

        var expected = new Dictionary<string, List<(string, string)>>
        {
            ["orders"] = [(first, used), (last, fresh)],
            ["refunds"] = [(refund, other)],
        };
        Ensure(Py.Equal(byGroup, expected), $"the FIFO queue received {Py.Repr(byGroup)}; neither republish of {Py.Repr(used)} may appear");
    }

    /// <summary>Receive and delete in arrival order until every body in <paramref name="lastBodies"/> is seen.</summary>
    private static async Task<List<Message>> CollectThrough(FidelityContext ctx, string url, HashSet<string> lastBodies, double budgetS)
    {
        var sqs = ctx.Sqs;
        var got = new List<Message>();
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(budgetS))
        {
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5,
                MessageSystemAttributeNames = ["MessageDeduplicationId", "MessageGroupId"],
            })).Messages ?? [];
            foreach (var m in batch)
            {
                await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
            }

            got.AddRange(batch);
            if (lastBodies.IsSubsetOf(got.Select(m => m.Body)))
            {
                return got;
            }
        }

        throw Fail($"{Py.Repr(lastBodies.Order(StringComparer.Ordinal).ToList())} did not all reach the FIFO queue in {budgetS}s");
    }
}
