// Translated from behavioral/sqs/check_purge_queue_path_only_word_account_url_refused.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.purge-queue-path-only-word-account-url-refused</summary>
[Category("AwsEvaluationSuite")]
public sealed class PurgeQueuePathOnlyWordAccountUrlRefused
{
    private const string Body = "survives-a-refused-purge";

    /// <summary>
    /// PurgeQueue given a path-only QueueUrl whose account segment is a word is refused as
    /// InvalidAddress naming the service endpoint; the stored message survives, a purge of the real
    /// queue empties it, and an immediate second purge is refused as already in progress.
    /// </summary>
    [Test]
    [DisplayName("sqs.purge-queue-path-only-word-account-url-refused")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.Validation, "a second PurgeQueue within 60 seconds succeeded instead of being rejected with PurgeQueueInProgress")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-sqs-purgepath-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var sent = await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = Body });

        // ctx.service_url: the endpoint the client sends to, which is AWS's own here.
        var endpoint = $"https://sqs.{ctx.Region}.amazonaws.com";
        var (code, message) = await Refusal(() => sqs.PurgeQueueAsync(new PurgeQueueRequest { QueueUrl = $"/queue-owner/{name}" }));
        var expected = $"The address {endpoint}/ is not valid for this endpoint.";
        Ensure(code == "InvalidAddress", $"a word account segment gave code '{code}'");
        Ensure(message == expected, $"InvalidAddress message was '{message}', expected '{expected}'");

        var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 10, VisibilityTimeout = 0,
        })).Messages ?? [];
        Ensure(got.Select(m => (m.MessageId, m.Body)).SequenceEqual([(sent.MessageId, Body)]),
            $"after the refused purge the queue returned [{string.Join(", ", got.Select(m => (m.MessageId, m.Body)))}], " +
            "expected only the stored message");

        await sqs.PurgeQueueAsync(new PurgeQueueRequest { QueueUrl = url });
        (code, message) = await Refusal(() => sqs.PurgeQueueAsync(new PurgeQueueRequest { QueueUrl = url }));
        const string head = "Only one PurgeQueue operation on ";
        const string tail = " is allowed every 60 seconds.";
        Ensure(code == "AWS.SimpleQueueService.PurgeQueueInProgress", $"a second purge right after the first gave code '{code}'");
        Ensure(message.StartsWith(head, StringComparison.Ordinal) && message.EndsWith(tail, StringComparison.Ordinal),
            $"PurgeQueueInProgress message was '{message}', expected '{head}' + the queue name + '{tail}'");

        // AWS deletes purged messages within 60 seconds; the stored message is still visible, so a
        // purge that removed nothing keeps returning it.
        var deadline = FidelityTime.StartNew();
        var budget = BudgetSeconds(ctx, 120.0, 30.0);
        while (((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 1, VisibilityTimeout = 0,
        })).Messages ?? []).Count > 0)
        {
            if (deadline.Elapsed.TotalSeconds > budget)
            {
                throw Fail("the stored message was still delivered long after the purge");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        var left = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
        Ensure(left.Count == 0, $"a long poll after the purge returned {left.Count} message(s), expected none");
    }

    /// <summary>A wait bounded by cap_s and by the runner's remaining time less reserve_s, at least 1 s.</summary>
    private static double BudgetSeconds(FidelityContext ctx, double capSeconds, double reserveSeconds = 0.0) =>
        Math.Max(1.0, Math.Min(capSeconds, ctx.TimeLeftSeconds - reserveSeconds));

    /// <summary>(code, message) of the ClientError ``fn`` raises; a call that succeeds fails the check.</summary>
    private static async Task<(string, string)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code ?? "", error.Message ?? "");
        }

        throw Fail($"expected a refusal, but the call returned {answer}");
    }
}
