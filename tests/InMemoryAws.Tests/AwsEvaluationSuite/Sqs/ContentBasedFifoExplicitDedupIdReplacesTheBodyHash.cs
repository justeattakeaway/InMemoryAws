// Translated from behavioral/sqs/check_content_based_fifo_explicit_dedup_id_replaces_the_body_hash.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Security.Cryptography;
using System.Text;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.content-based-fifo-explicit-dedup-id-replaces-the-body-hash</summary>
[Category("AwsEvaluationSuite")]
public sealed class ContentBasedFifoExplicitDedupIdReplacesTheBodyHash
{
    private const string Check = "content-based-fifo-explicit-dedup-id-replaces-the-body-hash";

    /// <summary>
    /// On a content-based FIFO queue an explicit MessageDeduplicationId replaces the body hash:
    /// a new body under a used id is dropped, and that body's own hash stays unused.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_SendMessage.html
    /// </summary>
    [Test]
    [DisplayName("sqs.content-based-fifo-explicit-dedup-id-replaces-the-body-hash")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var runId = Guid.NewGuid().ToString("N")[..10];
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-cbd-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.DropQueue(sqs, url));

        var token = $"order-{runId}";
        var alpha = $"alpha payload {runId}";
        var beta = $"beta payload {runId}";

        async Task<string> Send(string body, string? dedupId = null)
        {
            var request = new SendMessageRequest { QueueUrl = url, MessageBody = body, MessageGroupId = "orders" };
            if (dedupId is not null)
            {
                request.MessageDeduplicationId = dedupId;
            }

            return (await sqs.SendMessageAsync(request)).MessageId;
        }

        var first = await Send(alpha, token);
        var repeat = await Send(beta, token);
        Ensure(repeat == first,
            $"a different body under an already-used explicit id must be treated as a duplicate and answer the original MessageId '{first}'; got '{repeat}'");

        // beta's hash was never used: the explicit id replaced it on the dropped send.
        var betaHashed = await Send(beta);
        Ensure(betaHashed != first,
            $"an id-less send of the body dropped under the explicit id was collapsed into it ('{betaHashed}'); the body hash must not have been consumed");
        var alphaHashed = await Send(alpha);
        Ensure(alphaHashed != first && alphaHashed != betaHashed,
            $"an id-less send of the first body returned an existing MessageId '{alphaHashed}'; its hash was never used, because that send carried an explicit id");

        var seen = await TakeAll(sqs, url, 3);
        (string, string, string)[] expected =
        [
            (first, alpha, token),
            (betaHashed, beta, BodyHash(beta)),
            (alphaHashed, alpha, BodyHash(alpha)),
        ];
        Ensure(seen.SequenceEqual(expected),
            "the queue must hold exactly three messages in send order, each carrying the id that deduplicated it " +
            $"(explicit, then the SHA-256 of each body): got [{string.Join(", ", seen)}], expected [{string.Join(", ", expected)}]");
    }

    private static string BodyHash(string body) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)));

    /// <summary>(MessageId, Body, MessageDeduplicationId) of each message, deleted as it is read.</summary>
    private static async Task<List<(string, string, string)>> TakeAll(AmazonSQSClient sqs, string url, int want)
    {
        List<(string, string, string)> seen = [];
        var quiet = 0;
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(60) && quiet < 2)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, MessageSystemAttributeNames = ["MessageDeduplicationId"],
            })).Messages ?? [];
            foreach (var m in got)
            {
                seen.Add((m.MessageId, m.Body, m.Attributes["MessageDeduplicationId"]));
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }

            quiet = got.Count == 0 && seen.Count >= want ? quiet + 1 : 0;
        }

        return seen;
    }
}
