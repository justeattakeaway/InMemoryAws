// Translated from behavioral/sns/check_fifo_explicit_dedup_id_overrides_the_content_hash.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.fifo-explicit-dedup-id-overrides-the-content-hash</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoExplicitDedupIdOverridesTheContentHash
{
    private const string Check = "fifo-explicit-dedup-id-overrides-the-content-hash";

    /// <summary>
    /// On a content-deduplicated FIFO topic an explicit MessageDeduplicationId replaces the body
    /// hash: one body sent under two ids is delivered twice, and a repeat of the first id is withheld.
    /// </summary>
    [Test]
    [DisplayName("sns.fifo-explicit-dedup-id-overrides-the-content-hash")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateNamedFifoTopic(ctx, FidelityContext.UniqueName("sim2real-sns-cbdovr-") + ".fifo", Check, contentBased: true);
        var (url, queueArn) = await CreateNamedFifoQueue(ctx, FidelityContext.UniqueName("sim2real-sns-cbdovr-q-") + ".fifo", Check, topicArn);
        var sub = await Subscribe(ctx, topicArn, queueArn);
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var attrs = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes ?? [];
            if (attrs.GetValueOrDefault("PendingConfirmation") == "false")
            {
                break;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(60))
            {
                throw Fail($"queue subscription never confirmed: {Py.Repr(attrs)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        var token = FidelityContext.UniqueName("sim2real-ovr-");
        var body = $"{token}-same-body";
        const string group = "orders";

        var first = await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = body, MessageGroupId = group, MessageDeduplicationId = $"{token}-id-one",
        });
        Ensure(LowercaseUuid.IsMatch(first.MessageId ?? "") && IsDigits(first.SequenceNumber),
            $"the first publish did not answer a UUID MessageId and a decimal SequenceNumber: {PublishRepr(first)}");
        var second = await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = body, MessageGroupId = group, MessageDeduplicationId = $"{token}-id-two",
        });
        Ensure(second.MessageId != first.MessageId,
            "the same body under a second explicit id was collapsed onto the first message: " +
            $"{Py.Repr(first.MessageId)} then {Py.Repr(second.MessageId)}");
        Ensure(BigInteger.Parse(second.SequenceNumber, CultureInfo.InvariantCulture) > BigInteger.Parse(first.SequenceNumber, CultureInfo.InvariantCulture),
            "the second id did not advance the group's sequence: " +
            $"{Py.Repr(first.SequenceNumber)} then {Py.Repr(second.SequenceNumber)}");

        var repeat = await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = $"{token}-other-body", MessageGroupId = group, MessageDeduplicationId = $"{token}-id-one",
        });
        Ensure((repeat.MessageId, repeat.SequenceNumber) == (first.MessageId, first.SequenceNumber),
            "a new body reusing the first explicit id was not answered as its duplicate: " +
            $"{PublishRepr(repeat)} against {PublishRepr(first)}");

        var sentinel = $"{token}-sentinel";
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = sentinel, MessageGroupId = group });

        var delivered = await BodiesUntil(ctx, url, sentinel);
        Ensure(delivered.SequenceEqual(new List<string?> { body, body, sentinel }),
            $"expected the shared body twice and then the sentinel, got {Py.Repr(delivered)}");
    }

    /// <summary>Every notification body the queue yields, in order, through the one equal to <paramref name="last"/>.</summary>
    private static async Task<List<string?>> BodiesUntil(FidelityContext ctx, string url, string last, double budgetS = 120.0)
    {
        var sqs = ctx.Sqs;
        var seen = new List<string?>();
        var deadline = FidelityTime.StartNew();
        while (!seen.Contains(last))
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"{Py.Repr(last)} never reached the queue; got {Py.Repr(seen)}");
            }

            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
            foreach (var msg in resp.Messages ?? [])
            {
                seen.Add((string?)JsonNode.Parse(msg.Body)!["Message"]);
                await sqs.DeleteMessageAsync(url, msg.ReceiptHandle);
            }
        }

        return seen;
    }
}
