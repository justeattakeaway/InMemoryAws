// Translated from behavioral/sqs/check_receipt_handle_padded_past_1024_characters_still_acts_on_its_message.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.receipt-handle-padded-past-1024-characters-still-acts-on-its-message</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReceiptHandlePaddedPast1024CharactersStillActsOnItsMessage
{
    private const string Check = "receipt-handle-padded-past-1024-characters-still-acts-on-its-message";
    private const int HideS = 300;

    /// <summary>
    /// A real receipt handle with characters appended past 1,024 still names its message:
    /// ChangeMessageVisibility with a 1,025-character form makes it visible again, and
    /// DeleteMessage with a 2,048-character form removes it, so the queue drains to empty.
    /// </summary>
    [Test]
    [DisplayName("sqs.receipt-handle-padded-past-1024-characters-still-acts-on-its-message")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-rhpad-"), Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        const string reshown = "reshown-by-padded-handle";
        const string removed = "removed-by-padded-handle";
        foreach (var body in new[] { reshown, removed })
        {
            await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });
        }

        var handles = await ReceiveAll(sqs, url, 2);

        var shortHandle = handles[reshown];
        var widened = shortHandle + new string('x', 1025 - shortHandle.Length);
        Ensure(widened.Length == 1025, $"padded handle is {widened.Length} characters");
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = widened, VisibilityTimeout = 0 });

        // Only the message whose visibility was cleared can come back inside its hide window.
        var back = await ReceiveAll(sqs, url, 1);
        Ensure(back.Keys.ToHashSet().SetEquals([reshown]),
            $"after clearing visibility the queue returned [{string.Join(", ", back.Keys.Order(StringComparer.Ordinal))}]");

        var longForm = handles[removed] + new string('x', 2048 - handles[removed].Length);
        Ensure(longForm.Length == 2048, $"padded handle is {longForm.Length} characters");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = longForm });
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = back[reshown] });

        // Undeleted, the second message would stay in flight for its whole hide window.
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var counts = await Counts(sqs, url);
            if (counts == ("0", "0"))
            {
                break;
            }

            if (deadline.Elapsed.TotalSeconds > 120)
            {
                throw Fail($"queue still counts {counts} (visible, in flight) after 120s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }

        var late = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5 })).Messages ?? [];
        Ensure(late.Count == 0, $"a drained queue returned [{string.Join(", ", late.Select(m => m.Body))}]");
    }

    /// <summary>Body -> receipt handle for ``want`` distinct messages, each hidden for ``_HIDE_S``.</summary>
    private static async Task<Dictionary<string, string>> ReceiveAll(AmazonSQSClient sqs, string url, int want, double budgetS = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        var got = new Dictionary<string, string>();
        while (got.Count < want)
        {
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 5, VisibilityTimeout = HideS,
            })).Messages ?? [])
            {
                got[m.Body] = m.ReceiptHandle;
            }

            if (got.Count < want && deadline.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"received [{string.Join(", ", got.Keys.Order(StringComparer.Ordinal))}] after {budgetS}s, wanted {want}");
            }
        }

        return got;
    }

    private static async Task<(string, string)> Counts(AmazonSQSClient sqs, string url)
    {
        var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = url,
            AttributeNames = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"],
        })).Attributes!;
        return (attrs["ApproximateNumberOfMessages"], attrs["ApproximateNumberOfMessagesNotVisible"]);
    }
}
