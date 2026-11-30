// Translated from behavioral/sns__sqs/check_topic_raised_to_one_mib_delivers_a_large_payload_intact.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.topic-raised-to-one-mib-delivers-a-large-payload-intact</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicRaisedToOneMibDeliversALargePayloadIntact
{
    private const string Check = "topic-raised-to-one-mib-delivers-a-large-payload-intact";
    private const int OneMib = 1024 * 1024;
    private const int PayloadBytes = 700 * 1024;

    /// <summary>
    /// A topic whose MaximumMessageSize is raised to 1 MiB accepts a payload above the 256 KiB
    /// default and delivers it to its SQS subscriber byte for byte.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.topic-raised-to-one-mib-delivers-a-large-payload-intact")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var oneMib = OneMib.ToString(CultureInfo.InvariantCulture);

        var topic = await CreateTopic(ctx, "sim2real-sns-large-", Check, attributes: new() { ["MaximumMessageSize"] = oneMib });
        var size = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes.GetValueOrDefault("MaximumMessageSize");
        Ensure(size == oneMib, $"MaximumMessageSize read back as {Py.Repr(size)}, expected {OneMib}");

        var (url, queueArn) = await CreateQueue(ctx, "sim2real-sqs-large-", Check, topic, attributes: new() { ["MaximumMessageSize"] = oneMib });
        await Subscribe(ctx, topic, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var body = Payload(Check, PayloadBytes);
        await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = body });

        var deadline = FidelityTime.StartNew();
        List<Message> received = [];
        while (received.Count == 0)
        {
            Ensure(deadline.Elapsed < TimeSpan.FromSeconds(120), "the large payload never reached the queue in 120s");
            received = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
        }

        var got = received[0].Body;
        await sqs.DeleteMessageAsync(url, received[0].ReceiptHandle);

        Ensure(Encoding.UTF8.GetByteCount(got) == PayloadBytes, $"delivered {Encoding.UTF8.GetByteCount(got)} bytes, published {PayloadBytes}");
        Ensure(got == body, "the delivered body differs from the published payload");
        var wantMd5 = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(body)));
        Ensure(received[0].MD5OfBody == wantMd5, $"MD5OfBody {Py.Repr(received[0].MD5OfBody)} is not the payload's digest {Py.Repr(wantMd5)}");
    }

    /// <summary>Deterministic printable text of <paramref name="size"/> bytes, chained hex digests of <paramref name="seed"/>.</summary>
    private static string Payload(string seed, int size)
    {
        var parts = new StringBuilder();
        var block = Encoding.UTF8.GetBytes(seed);
        while (parts.Length < size)
        {
            var hex = Convert.ToHexStringLower(SHA256.HashData(block));
            block = Encoding.ASCII.GetBytes(hex);
            parts.Append(hex);
        }

        return parts.ToString()[..size];
    }
}
