// Translated from behavioral/sqs/check_delete_queue_by_a_case_flipped_url_rejected_and_the_queue_survives.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.delete-queue-by-a-case-flipped-url-rejected-and-the-queue-survives</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteQueueByACaseFlippedUrlRejectedAndTheQueueSurvives
{
    private const string Check = "delete-queue-by-a-case-flipped-url-rejected-and-the-queue-survives";
    private const string Gone = "AWS.SimpleQueueService.NonExistentQueue";
    private const string GoneMsg = "The specified queue does not exist.";
    private const string Recent = "AWS.SimpleQueueService.QueueDeletedRecently";
    private const string RecentMsg = "You must wait 60 seconds after deleting a queue before you can create another with the same name.";

    /// <summary>
    /// Queue names are case-sensitive: DeleteQueue on a URL whose name differs only in case is
    /// refused NonExistentQueue and deletes nothing, while the exact URL deletes the queue, whose
    /// name CreateQueue then refuses QueueDeletedRecently.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_DeleteQueue.html
    /// </summary>
    [Test]
    [DisplayName("sqs.delete-queue-by-a-case-flipped-url-rejected-and-the-queue-survives")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.Validation, "CreateQueue with the name of a queue deleted moments earlier succeeded instead of QueueDeletedRecently")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-dqcase-") + "-Keep";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), Gone));
        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "still here" });

        var flipped = FlipName(url);
        Ensure(flipped != url && flipped.ToLowerInvariant() == url.ToLowerInvariant(),
            $"the flipped URL must differ from the queue URL in case only; got '{flipped}'");
        var got = await SqsFidelity.Refusal(() => sqs.DeleteQueueAsync(flipped));
        Ensure(got == (Gone, GoneMsg), $"DeleteQueue on the case-flipped URL answered {got}");

        // The refused delete left the queue and its message in place.
        var resolved = (await sqs.GetQueueUrlAsync(name)).QueueUrl;
        Ensure(resolved == url, $"GetQueueUrl after the refused delete gave '{resolved}', not the queue");
        var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = 10 })).Messages ?? [];
        Ensure(msgs.Select(m => m.Body).SequenceEqual(["still here"]),
            $"after the refused delete the queue held {SqsFidelity.Repr(msgs.Select(m => m.Body))}");

        await sqs.DeleteQueueAsync(url);
        // The exact delete took effect: the name is now held back from reuse for 60 seconds.
        var reused = await SqsFidelity.Refusal(() => Recreate(ctx, sqs, name));
        Ensure(reused == (Recent, RecentMsg), $"CreateQueue of the deleted name answered {reused}");
    }

    /// <summary>CreateQueue for <paramref name="name"/>; a queue it does create is deleted at cleanup.</summary>
    private static async Task<string> Recreate(FidelityContext ctx, AmazonSQSClient sqs, string name)
    {
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), Gone));
        return url;
    }

    /// <summary>The same queue URL with only the queue-name path segment's letter case swapped.</summary>
    private static string FlipName(string url)
    {
        var slash = url.LastIndexOf('/');
        var swapped = new string(url[(slash + 1)..].Select(c => char.IsUpper(c) ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c)).ToArray());
        return url[..(slash + 1)] + swapped;
    }
}
