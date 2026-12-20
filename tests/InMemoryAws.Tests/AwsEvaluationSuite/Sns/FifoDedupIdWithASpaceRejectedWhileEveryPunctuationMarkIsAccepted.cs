// Translated from behavioral/sns/check_fifo_dedup_id_with_a_space_rejected_while_every_punctuation_mark_is_accepted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.fifo-dedup-id-with-a-space-rejected-while-every-punctuation-mark-is-accepted</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoDedupIdWithASpaceRejectedWhileEveryPunctuationMarkIsAccepted
{
    private const string Tag = "dedup-charset";

    /// <summary>Python's <c>string.punctuation</c>.</summary>
    private const string Punctuation = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";

    /// <summary>
    /// A FIFO Publish whose MessageDeduplicationId holds a space is refused and delivers nothing,
    /// while a 128-character id using every allowed punctuation mark is accepted and delivered as sent.
    /// </summary>
    [Test]
    [DisplayName("sns.fifo-dedup-id-with-a-space-rejected-while-every-punctuation-mark-is-accepted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        // A FIFO topic with explicit deduplication and a confirmed FIFO queue subscription.
        var topicArn = await CreateNamedFifoTopic(ctx, FidelityContext.UniqueName("sim2real-sns-dedupchars-") + ".fifo", Tag, contentBased: null);
        var (url, queueArn) = await CreateNamedFifoQueue(ctx, FidelityContext.UniqueName("sim2real-sns-dedupchars-q-") + ".fifo", Tag, topicArn);
        await SubscribeConfirmed(ctx, topicArn, queueArn, raw: false, _ => "the FIFO queue subscription was not confirmed within 60 s");

        var tag = FidelityContext.UniqueName("sim2real-chars-");
        var punctuated = (tag + Punctuation + new string('z', 128))[..128];
        Ensure(punctuated.Length == 128 && Punctuation.All(punctuated.Contains),
            $"the legal id must be 128 characters holding every punctuation mark: {Py.Repr(punctuated)}");
        // The refused id differs from the accepted one in a single character, a space.
        var spaced = punctuated[..^2] + " z";

        var refusedBody = $"{tag}-refused";
        var (code, message) = await Refusal(() => sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = refusedBody, MessageGroupId = "g", MessageDeduplicationId = spaced,
        }));
        Ensure((code, message) == ("InvalidParameter",
                "Invalid parameter: The MessageDeduplicationId parameter can only include " +
                "alphanumeric and punctuation characters. 1 to 128 in length"),
            $"a MessageDeduplicationId with a space gave {Py.Repr(code)}: {Py.Repr(message)}");

        var acceptedBody = $"{tag}-accepted";
        var accepted = await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = acceptedBody, MessageGroupId = "g", MessageDeduplicationId = punctuated,
        });
        Ensure(LowercaseUuid.IsMatch(accepted.MessageId ?? "") && IsDigits(accepted.SequenceNumber),
            $"the publish under the punctuated id did not answer a UUID MessageId and a decimal SequenceNumber: {PublishRepr(accepted)}");

        var sentinel = $"{tag}-sentinel";
        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = sentinel, MessageGroupId = "g", MessageDeduplicationId = $"{tag}-sentinel-id",
        });

        var got = await Received(ctx, url, sentinel);
        List<(string?, string?)> expected = [(acceptedBody, punctuated), (sentinel, $"{tag}-sentinel-id")];
        Ensure(got.SequenceEqual(expected),
            $"expected only the punctuated publish, under its own id, before the sentinel; got {Py.Repr(got)}");
    }

    /// <summary><c>(body, dedup id)</c> pairs in receive order up to and including the body <paramref name="through"/>.</summary>
    private static async Task<List<(string?, string?)>> Received(FidelityContext ctx, string url, string through)
    {
        var sqs = ctx.Sqs;
        var output = new List<(string?, string?)>();
        var deadline = FidelityTime.StartNew();
        while (output.Count == 0 || output[^1].Item1 != through)
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(120))
            {
                throw Fail($"{Py.Repr(through)} was not delivered within 120 s; received {Py.Repr(output)}");
            }

#pragma warning disable CS0618 // The check deliberately uses the legacy AttributeNames parameter.
            var resp = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, AttributeNames = ["MessageDeduplicationId"],
            });
#pragma warning restore CS0618
            foreach (var m in resp.Messages ?? [])
            {
                output.Add(((string?)JsonNode.Parse(m.Body)!["Message"], DedupIdOf(m)));
                await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
            }
        }

        return output;
    }
}
