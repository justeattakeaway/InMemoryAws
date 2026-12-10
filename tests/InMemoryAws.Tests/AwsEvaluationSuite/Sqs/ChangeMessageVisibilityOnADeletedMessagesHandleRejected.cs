// Translated from behavioral/sqs/check_change_message_visibility_on_a_deleted_messages_handle_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.change-message-visibility-on-a-deleted-messages-handle-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ChangeMessageVisibilityOnADeletedMessagesHandleRejected
{
    private const string Deleted = "consumed-and-deleted";
    private const string Held = "consumed-and-held";

    /// <summary>
    /// ChangeMessageVisibility on the receipt handle of a message already deleted is refused and
    /// brings nothing back, while the same call on an in-flight sibling's handle releases that sibling
    /// for redelivery.
    /// </summary>
    [Test]
    [DisplayName("sqs.change-message-visibility-on-a-deleted-messages-handle-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-behav-cmvdel-"),
            Attributes = new() { ["VisibilityTimeout"] = "300" },
            Tags = new() { ["sim2real"] = "sqs-visibility-after-delete" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        foreach (var body in new[] { Deleted, Held })
        {
            await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });
        }

        var handles = await Take(sqs, url, [Deleted, Held], 60);
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = handles[Deleted] });

        var got = await Refused(() => sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = url, ReceiptHandle = handles[Deleted], VisibilityTimeout = 0,
        }));
        var want = ("InvalidParameterValue",
            $"Value {handles[Deleted]} for parameter ReceiptHandle is invalid. Reason: Message does " +
            "not exist or is not available for visibility timeout change.");
        Ensure(got == want, $"visibility change on a deleted message: expected {want}, got {got}");

        var released = FidelityTime.StartNew();
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = url, ReceiptHandle = handles[Held], VisibilityTimeout = 0 });
        var again = await Take(sqs, url, [Held], 60);
        var latency = released.Elapsed.TotalSeconds;
        Ensure(again.Keys.ToHashSet().SetEquals([Held]),
            $"only the released sibling may come back, got [{string.Join(", ", again.Keys.Order(StringComparer.Ordinal))}]");
        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = again[Held] });

        var late = await Arrivals(sqs, url, Math.Max(10.0, 3 * latency));
        Ensure(late.Count == 0, $"the deleted message came back after the refused change: [{string.Join(", ", late)}]");
        List<string> names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"];
        var deadline = FidelityTime.StartNew();
        var depth = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = names })).Attributes;
        while (!IsEmpty(depth) && deadline.Elapsed < TimeSpan.FromSeconds(60))
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            depth = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = names })).Attributes;
        }

        Ensure(IsEmpty(depth),
            $"the queue must be empty once both messages are gone, read {{{string.Join(", ", depth.Select(kv => $"'{kv.Key}': '{kv.Value}'"))}}}");
    }

    private static bool IsEmpty(Dictionary<string, string> depth) =>
        depth.Count == 2 && depth.GetValueOrDefault("ApproximateNumberOfMessages") == "0" && depth.GetValueOrDefault("ApproximateNumberOfMessagesNotVisible") == "0";

    /// <summary>(Code, Message) of the ClientError ``fn`` raises; a success raises instead.</summary>
    private static async Task<(string, string)> Refused<T>(Func<Task<T>> fn)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code ?? "", error.Message ?? "");
        }

        throw Fail($"the visibility change was accepted, expected a refusal: {answer}");
    }

    /// <summary>Receive until every body in ``wanted`` arrived: body -> receipt handle of every arrival.</summary>
    private static async Task<Dictionary<string, string>> Take(AmazonSQSClient sqs, string url, HashSet<string> wanted, double budgetS)
    {
        var handles = new Dictionary<string, string>(StringComparer.Ordinal);
        var deadline = FidelityTime.StartNew();
        while (!wanted.IsSubsetOf(handles.Keys))
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"within {budgetS}s only [{string.Join(", ", handles.Keys.Order(StringComparer.Ordinal))}] arrived of [{string.Join(", ", wanted.Order(StringComparer.Ordinal))}]");
            }

            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [])
            {
                handles[m.Body] = m.ReceiptHandle;
            }
        }

        return handles;
    }

    /// <summary>Bodies received over ``window_s`` seconds, each deleted on arrival.</summary>
    private static async Task<List<string>> Arrivals(AmazonSQSClient sqs, string url, double windowS)
    {
        var seen = new List<string>();
        var start = FidelityTime.StartNew();
        while (start.Elapsed < TimeSpan.FromSeconds(windowS))
        {
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 })).Messages ?? [])
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
                seen.Add(m.Body);
            }
        }

        return seen;
    }
}
