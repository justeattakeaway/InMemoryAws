// Translated from behavioral/sns/check_fifo_content_based_dedup_hashes_only_the_body_and_an_explicit_id_overrides_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.fifo-content-based-dedup-hashes-only-the-body-and-an-explicit-id-overrides-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoContentBasedDedupHashesOnlyTheBodyAndAnExplicitIdOverridesIt
{
    private const string Check = "fifo-content-based-dedup-hashes-only-the-body-and-an-explicit-id-overrides-it";

    private const string GroupId = "orders";

    /// <summary>
    /// With ContentBasedDeduplication, a repeat body is withheld even with other attributes, an
    /// explicit MessageDeduplicationId overrides the hash, and a reused explicit id withholds a new body.
    /// </summary>
    [Test]
    [DisplayName("sns.fifo-content-based-dedup-hashes-only-the-body-and-an-explicit-id-overrides-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;

        var queue = FidelityContext.UniqueName("sim2real-sns-cbd-q-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queue, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        var queueArn = await QueueArn(ctx, url);

        var topic = FidelityContext.UniqueName("sim2real-sns-cbd-t-") + ".fifo";
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = topic,
            Attributes = new() { ["FifoTopic"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));

        await AllowTopic(ctx, url, queueArn, topicArn);
        await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var first = FidelityContext.UniqueName("body-first-");
        var second = FidelityContext.UniqueName("body-second-");
        var closing = FidelityContext.UniqueName("body-closing-");
        var explicitId = FidelityContext.UniqueName("explicit-id-");
        (string Label, string Message, string Variant, string? DedupId)[] sends =
        [
            ("hashed first body", first, "one", null),
            ("same body, other attributes", first, "two", null),
            ("same body, explicit id", first, "three", explicitId),
            ("new body, reused explicit id", second, "four", explicitId),
            ("new body, hashed", second, "five", null),
            ("closing body", closing, "six", null),
        ];
        foreach (var (label, message, variant, dedupId) in sends)
        {
            var resp = await sns.PublishAsync(new PublishRequest
            {
                TopicArn = topicArn, MessageGroupId = GroupId, Message = message, MessageAttributes = Attr(variant),
                MessageDeduplicationId = dedupId,
            });
            var messageId = resp.MessageId ?? "";
            var sequence = resp.SequenceNumber ?? "";
            Ensure(LowercaseUuid.IsMatch(messageId) && IsDigits(sequence),
                $"{label}: a FIFO publish, duplicate or not, must be accepted with a UUID MessageId " +
                $"and a decimal SequenceNumber, got {Py.Repr(messageId)} and {Py.Repr(sequence)}");
        }

        // One message group arrives in publish order, so the closing body bounds every earlier one.
        var delivered = await ReceiveThrough(ctx, url, closing);
        List<(string, string)> expected = [(first, "one"), (first, "three"), (second, "five"), (closing, "six")];
        Ensure(delivered.SequenceEqual(expected),
            "deliveries must be the first hashed body, its explicit-id repeat, the hashed new body " +
            $"and the closing body; expected variants one/three/five/six, got {Py.Repr(delivered)}");
    }

    private static Dictionary<string, SnsMessageAttributeValue> Attr(string value) =>
        new() { ["variant"] = new SnsMessageAttributeValue { DataType = "String", StringValue = value } };

    /// <summary>(body, variant attribute) of every delivery, in queue order, up to and including <paramref name="last"/>.</summary>
    private static async Task<List<(string, string)>> ReceiveThrough(FidelityContext ctx, string url, string last, double budgetS = 120.0)
    {
        var sqs = ctx.Sqs;
        var start = FidelityTime.StartNew();
        var got = new List<(string, string)>();
        while (true)
        {
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageAttributeNames = ["All"],
            });
            foreach (var m in resp.Messages ?? [])
            {
                var variant = m.MessageAttributes?.GetValueOrDefault("variant")?.StringValue ?? "";
                got.Add((m.Body, variant));
                await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
            }

            if (got.Any(g => g.Item1 == last))
            {
                return got;
            }

            if (start.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"{Py.Repr(last)} never arrived within {budgetS}s; received {Py.Repr(got)}");
            }
        }
    }
}
