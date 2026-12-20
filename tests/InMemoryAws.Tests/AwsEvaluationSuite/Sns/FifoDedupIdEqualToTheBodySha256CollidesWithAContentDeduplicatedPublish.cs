// Translated from behavioral/sns/check_fifo_dedup_id_equal_to_the_body_sha256_collides_with_a_content_deduplicated_publish.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.fifo-dedup-id-equal-to-the-body-sha256-collides-with-a-content-deduplicated-publish</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoDedupIdEqualToTheBodySha256CollidesWithAContentDeduplicatedPublish
{
    private const string Tag = "fifo-body-hash";

    /// <summary>
    /// Content-based deduplication keys a FIFO message by the SHA-256 of its body, so a later
    /// publish whose explicit MessageDeduplicationId is that hash is a duplicate and is not delivered.
    /// </summary>
    [Test]
    [DisplayName("sns.fifo-dedup-id-equal-to-the-body-sha256-collides-with-a-content-deduplicated-publish")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateNamedFifoTopic(ctx, FidelityContext.UniqueName("sim2real-sns-hash-") + ".fifo", Tag, contentBased: true);
        var (url, queueArn) = await CreateNamedFifoQueue(ctx, FidelityContext.UniqueName("sim2real-sns-hash-q-") + ".fifo", Tag, topicArn);
        await SubscribeConfirmed(ctx, topicArn, queueArn, raw: false, _ => "the queue subscription stayed pending for 60 s");

        var seed = FidelityContext.UniqueName("sim2real-hash-");
        var hashedBody = $"{seed}-hashed";
        var original = await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = hashedBody, MessageGroupId = "g" });
        Ensure(LowercaseUuid.IsMatch(original.MessageId ?? "") && IsDigits(original.SequenceNumber),
            $"the content-deduplicated publish did not answer a UUID MessageId and a decimal SequenceNumber: {PublishRepr(original)}");

        var colliding = await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = $"{seed}-colliding", MessageGroupId = "g", MessageDeduplicationId = Sha256Hex(hashedBody),
        });
        Ensure(colliding.MessageId == original.MessageId,
            "an explicit id equal to the earlier body's SHA-256 minted a new message: " +
            $"{Py.Repr(original.MessageId)} then {Py.Repr(colliding.MessageId)}");

        var controlBody = $"{seed}-control";
        var control = await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = controlBody, MessageGroupId = "g", MessageDeduplicationId = Sha256Hex($"{seed}-never-sent"),
        });
        Ensure(control.MessageId != original.MessageId,
            "an explicit id hashing a body never sent was collapsed onto the earlier message");

        var delivered = await DrainThrough(ctx, url, controlBody);
        List<(string?, string?)> expected =
        [
            (hashedBody, Sha256Hex(hashedBody)),
            (controlBody, Sha256Hex($"{seed}-never-sent")),
        ];
        Ensure(delivered.SequenceEqual(expected),
            $"expected the hashed body under its SHA-256 id and then the control, got {Py.Repr(delivered)}");
    }

    /// <summary><c>(body, dedup id)</c> of each delivery in receive order, through the <paramref name="stopBody"/> one.</summary>
    private static async Task<List<(string?, string?)>> DrainThrough(FidelityContext ctx, string url, string stopBody, double budgetS = 120.0)
    {
        var sqs = ctx.Sqs;
        var got = new List<(string?, string?)>();
        var deadline = FidelityTime.StartNew();
        while (!got.Any(g => g.Item1 == stopBody))
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"no delivery of {Py.Repr(stopBody)} within {budgetS}s; got {Py.Repr(got)}");
            }

#pragma warning disable CS0618 // The check deliberately uses the legacy AttributeNames parameter.
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, AttributeNames = ["MessageDeduplicationId"],
            });
#pragma warning restore CS0618
            foreach (var m in resp.Messages ?? [])
            {
                got.Add(((string?)JsonNode.Parse(m.Body)!["Message"], DedupIdOf(m)));
                await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
            }
        }

        return got;
    }
}
