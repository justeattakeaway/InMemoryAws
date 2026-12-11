// Translated from behavioral/sqs/check_fifo_send_with_empty_message_group_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-send-with-empty-message-group-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoSendWithEmptyMessageGroupIdRejected
{
    private const string Check = "fifo-send-with-empty-message-group-id-rejected";
    private static readonly string[] GoneCodes = ["AWS.SimpleQueueService.NonExistentQueue", "QueueDoesNotExist"];
    private const string MissingGroup = "The request must contain the parameter MessageGroupId.";

    /// <summary>
    /// A FIFO SendMessage whose MessageGroupId is the empty string is refused as if the parameter
    /// were absent (MissingParameter) and enqueues nothing; a one-character group id is accepted.
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-send-with-empty-message-group-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-fifo-emptygrp-") + ".fifo",
            Attributes = new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" },
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), GoneCodes));

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "grouped-control", MessageGroupId = "g" });

        var got = await Refusal(() => sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url, MessageBody = "ungrouped-subject", MessageGroupId = "",
        }));
        Ensure(got == ("MissingParameter", MissingGroup), $"empty group id refusal was {got}");

        var bodies = await Bodies(sqs, url, want: 1);
        Ensure(bodies.SequenceEqual(["grouped-control"]),
            $"the queue held [{string.Join(", ", bodies)}]; the refused send must not be enqueued");

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = "ungrouped-subject", MessageGroupId = "h" });
        bodies = await Bodies(sqs, url, want: 1);
        Ensure(bodies.SequenceEqual(["ungrouped-subject"]), $"the same body with group 'h' delivered [{string.Join(", ", bodies)}]");
    }

    /// <summary>(code, message) of the error <paramref name="fn"/> raises; an unexpected success fails too.</summary>
    private static async Task<(string? Code, string? Message)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"expected the send to be refused, but it was accepted: {result}");
    }

    /// <summary>Bodies received and deleted until <paramref name="want"/> arrived, plus one final poll.</summary>
    private static async Task<List<string>> Bodies(AmazonSQSClient sqs, string url, int want, double budgetS = 60.0)
    {
        var got = new Dictionary<string, string>();
        var deadline = FidelityTime.StartNew();
        while (got.Count < want && deadline.Elapsed.TotalSeconds < budgetS)
        {
            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [])
            {
                got[m.MessageId] = m.Body;
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
            }
        }

        foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [])
        {
            got[m.MessageId] = m.Body;
        }

        return [.. got.Values.Order(StringComparer.Ordinal)];
    }

    private static Func<Task> Teardown(Func<Task> undo, params string[] notFound)
        => async () =>
        {
            var error = await FidelityContext.CaptureError(undo);
            if (error is not null && !notFound.Contains(error.Code))
            {
                throw error.Exception;
            }
        };
}
