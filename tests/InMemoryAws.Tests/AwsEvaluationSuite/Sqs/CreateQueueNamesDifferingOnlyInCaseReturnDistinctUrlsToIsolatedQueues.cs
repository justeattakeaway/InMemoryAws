// Translated from behavioral/sqs/check_create_queue_names_differing_only_in_case_return_distinct_urls_to_isolated_queues.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.create-queue-names-differing-only-in-case-return-distinct-urls-to-isolated-queues</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateQueueNamesDifferingOnlyInCaseReturnDistinctUrlsToIsolatedQueues
{
    private const string Check = "create-queue-names-differing-only-in-case-return-distinct-urls-to-isolated-queues";
    private const string NoQueue = "AWS.SimpleQueueService.NonExistentQueue";
    private const string NoQueueMessage = "The specified queue does not exist.";

    /// <summary>
    /// Queue names are case-sensitive: two names differing only in case get two QueueUrls, each
    /// carrying only its own messages, and deleting one leaves the other serving.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ReceiveMessage.html
    /// </summary>
    [Test]
    [DisplayName("sqs.create-queue-names-differing-only-in-case-return-distinct-urls-to-isolated-queues")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var baseName = FidelityContext.UniqueName("sim2real-casepair-");
        var (lower, upper) = ($"{baseName}-qa", $"{baseName}-QA");

        var loUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = lower, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(loUrl), NoQueue));
        var upUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = upper, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(upUrl), NoQueue));

        Ensure(loUrl != upUrl, "CreateQueue returned one QueueUrl for two names differing in case");
        var loTail = new Uri(loUrl).AbsolutePath.TrimEnd('/').Split('/')[^1];
        var upTail = new Uri(upUrl).AbsolutePath.TrimEnd('/').Split('/')[^1];
        Ensure((loTail, upTail) == (lower, upper), $"the QueueUrls end in ('{loTail}', '{upTail}'), not the names as created");
        Ensure((await sqs.GetQueueUrlAsync(lower)).QueueUrl == loUrl, "GetQueueUrl(lower) differs");
        Ensure((await sqs.GetQueueUrlAsync(upper)).QueueUrl == upUrl, "GetQueueUrl(upper) differs");

        List<string> arns = [await SqsFidelity.QueueArn(sqs, loUrl), await SqsFidelity.QueueArn(sqs, upUrl)];
        var arnTails = arns.Select(a => a.Split(':')[^1]).ToList();
        Ensure(arnTails.SequenceEqual([lower, upper]), $"the QueueArns end in {SqsFidelity.Repr(arnTails)}, not the two names");

        var start = FidelityTime.StartNew();
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = loUrl, MessageBody = "for-lower" });
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = upUrl, MessageBody = "for-upper" });
        var loSeen = await Bodies(sqs, loUrl, "for-lower");
        var upSeen = await Bodies(sqs, upUrl, "for-upper");
        var latency = start.Elapsed.TotalSeconds;
        Ensure(loSeen.SequenceEqual(["for-lower"]), $"the lower-case queue delivered {SqsFidelity.Repr(loSeen)}");
        Ensure(upSeen.SequenceEqual(["for-upper"]), $"the upper-case queue delivered {SqsFidelity.Repr(upSeen)}");
        // Each queue's own message arrived within ``latency``; hold three times that (at least 10 s)
        // so a message routed to the other name would have surfaced too.
        var holdS = Math.Max(10.0, 3 * latency);
        await HoldEmpty(sqs, loUrl, holdS);
        await HoldEmpty(sqs, upUrl, holdS);

        await sqs.DeleteQueueAsync(upUrl);
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var error = await FidelityContext.CaptureError(() => sqs.GetQueueUrlAsync(upper));
            if (error is not null)
            {
                if (error.Code == NoQueue)
                {
                    break;
                }

                throw error.Exception;
            }

            Ensure(deadline.Elapsed < TimeSpan.FromSeconds(90), $"GetQueueUrl('{upper}') still resolves 90s after delete");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var got = await SqsFidelity.Refusal(() => sqs.GetQueueUrlAsync(upper));
        Ensure(got == (NoQueue, NoQueueMessage), $"GetQueueUrl of the deleted name gave {got}");
        // A deleted queue may accept sends for up to 60 s; poll until SendMessage is refused.
        deadline = FidelityTime.StartNew();
        var pause = 1.0;
        while (true)
        {
            var error = await FidelityContext.CaptureError(() => sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = upUrl, MessageBody = "to-deleted" }));
            if (error is not null)
            {
                got = (error.Code, error.Message ?? "");
                break;
            }

            Ensure(deadline.Elapsed < TimeSpan.FromSeconds(90), "SendMessage to the deleted queue still succeeds after 90s");
            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 8.0);
        }

        Ensure(got == (NoQueue, NoQueueMessage), $"SendMessage to the deleted queue gave {got}");

        Ensure((await sqs.GetQueueUrlAsync(lower)).QueueUrl == loUrl, "deleting the upper-case queue changed the lower-case queue's URL");
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = loUrl, MessageBody = "after-delete" });
        var after = await Bodies(sqs, loUrl, "after-delete");
        Ensure(after.SequenceEqual(["after-delete"]), $"the surviving queue delivered {SqsFidelity.Repr(after)} after the delete");
        await HoldEmpty(sqs, loUrl, 10.0);
    }

    /// <summary>Receive and delete until <paramref name="want"/> has arrived; return every body seen on the queue.</summary>
    private static async Task<List<string>> Bodies(AmazonSQSClient sqs, string url, string want, double budgetS = 60)
    {
        List<string> seen = [];
        var deadline = FidelityTime.StartNew();
        while (!seen.Contains(want))
        {
            Ensure(deadline.Elapsed.TotalSeconds < budgetS, $"'{want}' never arrived; the queue gave {SqsFidelity.Repr(seen)}");
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [])
            {
                seen.Add(m.Body);
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        return seen;
    }

    /// <summary>Receive for <paramref name="holdS"/> seconds, then wait for the counters; the queue must stay empty.</summary>
    private static async Task HoldEmpty(AmazonSQSClient sqs, string url, double holdS)
    {
        List<string> late = [];
        var end = FidelityTime.StartNew();
        while (end.Elapsed.TotalSeconds < holdS)
        {
            late.AddRange(((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [])
                .Select(m => m.Body));
        }

        Ensure(late.Count == 0, $"the drained queue delivered {SqsFidelity.Repr(late)} afterwards");
        await SqsFidelity.Poll(() => SqsFidelity.Counts(sqs, url), ("0", "0"), "the drained queue still reports counts after 90s", 90);
    }
}
