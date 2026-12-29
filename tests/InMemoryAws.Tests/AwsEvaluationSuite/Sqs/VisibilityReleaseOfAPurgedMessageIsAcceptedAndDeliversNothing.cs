// Translated from behavioral/sqs/check_visibility_release_of_a_purged_message_is_accepted_and_delivers_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Net;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.visibility-release-of-a-purged-message-is-accepted-and-delivers-nothing</summary>
[Category("AwsEvaluationSuite")]
[Category("TimeBased")]
public sealed class VisibilityReleaseOfAPurgedMessageIsAcceptedAndDeliversNothing
{
    private const string Check = "visibility-release-of-a-purged-message-is-accepted-and-delivers-nothing";
    private const int HoldS = 600;
    private const int PurgeS = 60;

    /// <summary>
    /// After PurgeQueue removes an in-flight message, ChangeMessageVisibility 0 with its handle is
    /// accepted yet delivers nothing, while the same release on an unpurged twin redelivers at once.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_PurgeQueue.html
    /// </summary>
    [Test]
    [DisplayName("sqs.visibility-release-of-a-purged-message-is-accepted-and-delivers-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var purged = await Queue(ctx, sqs, "sim2real-purgehandle-");
        var twin = await Queue(ctx, sqs, "sim2real-handletwin-");

        const string goneBody = "in flight when the queue is purged";
        const string twinBody = "in flight on the twin queue";
        var purgedHandle = await Take(sqs, purged, goneBody);
        var twinHandle = await Take(sqs, twin, twinBody);

        await sqs.PurgeQueueAsync(new PurgeQueueRequest { QueueUrl = purged });
        // The purge removes messages over up to 60 seconds; the handle is used once it has finished.
        await FidelityTime.Delay(TimeSpan.FromSeconds(PurgeS));

        var clock = FidelityTime.StartNew();
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = twin, ReceiptHandle = twinHandle, VisibilityTimeout = 0 });
        List<Message> returned = [];
        for (var i = 0; i < 3 && returned.Count == 0; i++)
        {
            returned = await Receive(sqs, twin, max: 10, wait: 10);
        }

        var latency = clock.Elapsed.TotalSeconds;
        Ensure(returned.Select(m => m.Body).ToHashSet().SetEquals([twinBody]), $"the twin's released message came back as {Bodies(returned)}");

        var answer = await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = purged, ReceiptHandle = purgedHandle, VisibilityTimeout = 0 });
        Ensure(answer.HttpStatusCode == HttpStatusCode.OK,
            $"ChangeMessageVisibility with the purged message's handle answered HTTP {(int)answer.HttpStatusCode}");

        // Held over a window derived from the twin's release-to-receive latency.
        var window = Math.Max(10.0, 3 * latency);
        clock = FidelityTime.StartNew();
        List<Message> seen = [];
        while (clock.Elapsed.TotalSeconds < window)
        {
            seen.AddRange(await Receive(sqs, purged, max: 10, wait: 5));
        }

        Ensure(seen.Count == 0, $"the release of a purged message delivered {Bodies(seen)} within {window:0}s");

        const string fresh = "sent after the purge finished";
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = purged, MessageBody = fresh });
        List<Message> after = [];
        clock = FidelityTime.StartNew();
        while (after.Count == 0 && clock.Elapsed.TotalSeconds < 60.0)
        {
            after = await Receive(sqs, purged, max: 10, wait: 10);
        }

        Ensure(after.Select(m => m.Body).ToHashSet().SetEquals([fresh]), $"the purged queue delivered {Bodies(after)} instead of only '{fresh}'");
    }

    private static async Task<string> Queue(FidelityContext ctx, AmazonSQSClient sqs, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        var url = await Create(ctx, sqs, name, Check, new() { ["VisibilityTimeout"] = $"{HoldS}" });
        Ensure(url.EndsWith($"/{ctx.Account}/{name}", StringComparison.Ordinal), "a queue URL does not end with the account and name");
        return url;
    }

    /// <summary>Send <paramref name="body"/>, receive it and return its receipt handle while it is in flight.</summary>
    private static async Task<string> Take(AmazonSQSClient sqs, string url, string body)
    {
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });
        List<Message> got = [];
        for (var i = 0; i < 3 && got.Count == 0; i++) // a long poll may rarely answer empty while the message is there
        {
            got = await Receive(sqs, url, max: 1, wait: 10);
        }

        Ensure(got.Select(m => m.Body).SequenceEqual([body]), $"receiving '{body}' gave {Bodies(got)}");
        var handle = got[0].ReceiptHandle;
        Ensure(IsHandle(handle), $"the receipt handle is of length {handle?.Length}");
        return handle!;
    }
}
