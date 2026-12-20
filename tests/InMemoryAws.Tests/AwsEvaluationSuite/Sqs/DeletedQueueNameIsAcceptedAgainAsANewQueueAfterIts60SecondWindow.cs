// Translated from behavioral/sqs/check_deleted_queue_name_is_accepted_again_as_a_new_queue_after_its_60_second_window.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.deleted-queue-name-is-accepted-again-as-a-new-queue-after-its-60-second-window</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletedQueueNameIsAcceptedAgainAsANewQueueAfterIts60SecondWindow
{
    private const string CodeRecent = "AWS.SimpleQueueService.QueueDeletedRecently";
    private const string MsgRecent = "You must wait 60 seconds after deleting a queue before you can create another with the same name.";
    private const string CodeMissing = "AWS.SimpleQueueService.NonExistentQueue";
    private const string MsgMissing = "The specified queue does not exist.";

    // The documented window is 60 s; the recreate poll gives it generous headroom so a slow window is
    // never graded as a failure. Only "refused right after the delete" and "eventually accepted" are
    // asserted, never how long the refusal lasted.
    private const double RecreateDeadlineS = 180;

    private static Dictionary<string, string> Tags() => new() { ["sim2real"] = "deleted-queue-name-is-accepted-again-after-its-window" };

    /// <summary>
    /// Right after DeleteQueue, CreateQueue with the same name is refused with QueueDeletedRecently;
    /// once the 60-second window passes the name is accepted again and comes back as a new queue
    /// with default attributes, not the deleted one.
    /// </summary>
    [Test]
    [DisplayName("sqs.deleted-queue-name-is-accepted-again-as-a-new-queue-after-its-60-second-window")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.Validation, "CreateQueue with the name of a queue deleted moments earlier succeeded instead of QueueDeletedRecently")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.RealTimeBudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-qdr-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["VisibilityTimeout"] = "45" }, Tags = Tags(),
        })).QueueUrl;
        var deleted = false;
        ctx.OnCleanup(async () =>
        {
            if (!deleted)
            {
                await sqs.DeleteQueueAsync(url);
            }
        });
        await sqs.DeleteQueueAsync(url);
        deleted = true;

        var (code, msg) = await SqsFidelity.Refusal(() => sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = Tags() }));
        Ensure(code == CodeRecent, $"recreating a just-deleted name gave code '{code}'");
        Ensure(msg == MsgRecent, $"recreating a just-deleted name gave message '{msg}'");

        (code, msg) = await SqsFidelity.Refusal(() => sqs.GetQueueUrlAsync(name));
        Ensure((code, msg) == (CodeMissing, MsgMissing), $"the refused recreate left something resolvable: GetQueueUrl gave {(code, msg)}");

        // Positive control: the refusal is about the deleted name, not CreateQueue in general.
        var other = FidelityContext.UniqueName("sim2real-behav-qdr-other-");
        var otherUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = other, Tags = Tags() })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(otherUrl));
        Ensure((await sqs.GetQueueUrlAsync(other)).QueueUrl == otherUrl, "positive control: a fresh name was not resolvable after CreateQueue");

        var deadline = FidelityTime.StartNew();
        string? newUrl = null;
        string? last = null;
        while (deadline.Elapsed.TotalSeconds < RecreateDeadlineS)
        {
            var (created, error) = await FidelityContext.Capture(() => sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = Tags() }));
            if (error is null)
            {
                newUrl = created!.QueueUrl;
                break;
            }

            last = error.Code;
            Ensure(last == CodeRecent, $"while waiting out the window, CreateQueue failed with '{last}' instead of '{CodeRecent}'");
            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
        }

        Ensure(newUrl is not null,
            $"the deleted name was still refused {RecreateDeadlineS}s after the delete (last code '{last}'); the documented window is 60s");
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(newUrl));

        var vt = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = newUrl, AttributeNames = ["VisibilityTimeout"] }))
            .Attributes["VisibilityTimeout"];
        Ensure(vt == "30",
            $"the recreated queue reports VisibilityTimeout='{vt}'; a new queue created without attributes must have the default '30', not the deleted queue's '45'");
    }
}
