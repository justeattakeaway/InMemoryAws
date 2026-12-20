// Translated from behavioral/sns/check_fifo_content_hash_ignores_message_attributes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using SnsMessageAttributeValue = Amazon.SimpleNotificationService.Model.MessageAttributeValue;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.fifo-content-hash-ignores-message-attributes</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoContentHashIgnoresMessageAttributes
{
    private const string Tag = "content-hash-attributes";

    /// <summary>
    /// Content-based deduplication hashes only the message body: a repeat of a body carrying other
    /// message attributes is the same message, delivered once with the first publish's attributes.
    /// </summary>
    [Test]
    [DisplayName("sns.fifo-content-hash-ignores-message-attributes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topic = await CreateNamedFifoTopic(ctx, FidelityContext.UniqueName("sim2real-sns-attrhash-") + ".fifo", Tag, contentBased: true);
        var (queueUrl, queueArn) = await CreateNamedFifoQueue(ctx, FidelityContext.UniqueName("sim2real-sns-attrhash-q-") + ".fifo", Tag, topic);
        await SubscribeConfirmed(ctx, topic, queueArn, raw: false, _ => "the FIFO queue subscription did not confirm in 60 s");

        var body = FidelityContext.UniqueName("sim2real-attrhash-body-");
        var first = await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = body, MessageGroupId = "g", MessageAttributes = Attr("blue") });
        Ensure(LowercaseUuid.IsMatch(first.MessageId ?? "") && IsDigits(first.SequenceNumber),
            $"the first publish did not answer a UUID MessageId and a decimal SequenceNumber: {PublishRepr(first)}");
        var repeat = await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = body, MessageGroupId = "g", MessageAttributes = Attr("green") });
        Ensure((repeat.MessageId, repeat.SequenceNumber) == (first.MessageId, first.SequenceNumber),
            $"changing only the attributes made a new message: {PublishRepr(first)} then {PublishRepr(repeat)}");

        var finalBody = body + "-final";
        var final = await sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = finalBody, MessageGroupId = "g", MessageAttributes = Attr("blue") });
        Ensure(final.MessageId != first.MessageId,
            "a different body under the same attributes was collapsed onto the first message");

        var seen = (await EnvelopesThrough(ctx, queueUrl, finalBody))
            .Select(e => ((string?)e["Message"], (string?)e["MessageAttributes"]?["variant"]?["Value"], (string?)e["MessageId"]))
            .ToList();
        List<(string?, string?, string?)> expected = [(body, "blue", first.MessageId), (finalBody, "blue", final.MessageId)];
        Ensure(seen.SequenceEqual(expected),
            $"expected the body once with its first attributes, then the final body; got {Py.Repr(seen)}");
    }

    private static Dictionary<string, SnsMessageAttributeValue> Attr(string value) =>
        new() { ["variant"] = new SnsMessageAttributeValue { DataType = "String", StringValue = value } };

    /// <summary>Delivered notification envelopes, in receive order, through the one carrying <paramref name="finalBody"/>.</summary>
    private static async Task<List<JsonObject>> EnvelopesThrough(FidelityContext ctx, string queueUrl, string finalBody)
    {
        var sqs = ctx.Sqs;
        var envs = new List<JsonObject>();
        var deadline = FidelityTime.StartNew();
        while (envs.Count == 0 || (string?)envs[^1]["Message"] != finalBody)
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(120))
            {
                throw Fail($"{Py.Repr(finalBody)} did not arrive in 120 s; got [{string.Join(", ", envs.Select(ReprJson))}]");
            }

            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 });
            foreach (var m in resp.Messages ?? [])
            {
                envs.Add(JsonNode.Parse(m.Body)!.AsObject());
                await sqs.DeleteMessageAsync(queueUrl, m.ReceiptHandle);
            }
        }

        return envs;
    }
}
