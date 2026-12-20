// Translated from behavioral/sqs/check_dead_lettered_messages_source_handle_visibility_change_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.dead-lettered-messages-source-handle-visibility-change-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeadLetteredMessagesSourceHandleVisibilityChangeRejected
{
    private const string Check = "dead-lettered-messages-source-handle-visibility-change-rejected";
    private const string QueueGone = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// Once a message moves to its DLQ, the receipt handle its source issued is refused for a
    /// visibility change and a delete through it leaves the DLQ copy in place, while a held message's
    /// handle on the same source still changes its visibility.
    /// </summary>
    [Test]
    [DisplayName("sqs.dead-lettered-messages-source-handle-visibility-change-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var stem = FidelityContext.UniqueName("sim2real-dl-handle-");
        var (dlqUrl, dlqArn) = await MakeQueue(ctx, sqs, stem + "-dl", []);
        var (srcUrl, _) = await MakeQueue(ctx, sqs, stem + "-src", new() { ["RedrivePolicy"] = SqsFidelity.RedrivePolicy(dlqArn, 3) });

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = srcUrl, MessageBody = "poison" });
        var first = await Exhaust(sqs, srcUrl, "poison");
        Ensure((await DlqBodies(ctx, sqs, dlqUrl, "poison")).SequenceEqual(["poison"]), "the message never reached the DLQ");

        var (code, message) = await SqsFidelity.Refusal(() => sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest
        {
            QueueUrl = srcUrl, ReceiptHandle = first, VisibilityTimeout = 300,
        }));
        Ensure(code == "InvalidParameterValue",
            $"a visibility change through the dead-lettered message's source handle gave '{code}', expected InvalidParameterValue");
        const string tail = " for parameter ReceiptHandle is invalid. Reason: Message does not exist or is not available " +
            "for visibility timeout change.";
        Ensure(message.StartsWith("Value ", StringComparison.Ordinal) && message.EndsWith(tail, StringComparison.Ordinal),
            $"the refusal's message, {message.Length} characters long, is not 'Value <handle>{tail}'");

        await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = srcUrl, ReceiptHandle = first });
        Ensure((await DlqBodies(ctx, sqs, dlqUrl, "poison")).SequenceEqual(["poison"]),
            "a delete through the source's stale handle removed the dead-lettered copy");

        await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = srcUrl, MessageBody = "healthy" });
        var held = await ReceiveOne(sqs, srcUrl, "healthy", 300);
        await sqs.ChangeMessageVisibilityAsync(new ChangeMessageVisibilityRequest { QueueUrl = srcUrl, ReceiptHandle = held.ReceiptHandle, VisibilityTimeout = 0 });
        var again = await ReceiveOne(sqs, srcUrl, "healthy", 300);
        Ensure(again.MessageId == held.MessageId, "the message released by a visibility change came back under a different MessageId");
    }

    /// <summary><paramref name="capS"/>, or what the runner has left less a margin for cleanup.</summary>
    private static double WaitBudget(FidelityContext ctx, double capS) => Math.Max(5.0, Math.Min(capS, ctx.TimeLeftSeconds - 60));

    private static async Task<(string Url, string Arn)> MakeQueue(FidelityContext ctx, AmazonSQSClient sqs, string name, Dictionary<string, string> attributes)
    {
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Attributes = attributes, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), QueueGone));
        return (url, await SqsFidelity.QueueArn(sqs, url));
    }

    /// <summary>Long-poll <paramref name="url"/> until <paramref name="body"/> is returned, hidden for <paramref name="visibility"/> seconds.</summary>
    private static async Task<Message> ReceiveOne(AmazonSQSClient sqs, string url, string body, int visibility)
    {
        for (var i = 0; i < 6; i++)
        {
            var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, VisibilityTimeout = visibility, WaitTimeSeconds = 2,
            })).Messages ?? [];
            foreach (var m in got)
            {
                if (m.Body == body)
                {
                    return m;
                }
            }
        }

        throw Fail($"'{body}' was never received from its queue");
    }

    /// <summary>Receive <paramref name="body"/> with zero visibility until it leaves <paramref name="url"/>; its first receipt handle.</summary>
    private static async Task<string> Exhaust(AmazonSQSClient sqs, string url, string body)
    {
        string? first = null;
        for (var i = 0; i < 12; i++)
        {
            var got = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, VisibilityTimeout = 0, WaitTimeSeconds = 2,
            })).Messages ?? []).Where(m => m.Body == body).ToList();
            if (got.Count > 0 && first is null)
            {
                first = got[0].ReceiptHandle;
                Ensure(first is { Length: > 20 },
                    $"the receive issued a receipt handle of length {first?.Length ?? 0}, expected a non-empty opaque string");
            }
            else if (got.Count == 0 && first is not null)
            {
                return first;
            }
        }

        throw Fail($"'{body}' {(first is not null ? "never left" : "never reached")} its source queue");
    }

    /// <summary>Peek the DLQ with zero visibility until <paramref name="want"/> is seen; the bodies seen on that read.</summary>
    private static async Task<List<string>> DlqBodies(FidelityContext ctx, AmazonSQSClient sqs, string dlqUrl, string want)
    {
        var budget = WaitBudget(ctx, 90);
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var bodies = ((await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = dlqUrl, MaxNumberOfMessages = 1, VisibilityTimeout = 0, WaitTimeSeconds = 1,
            })).Messages ?? []).Select(m => m.Body).ToList();
            if (bodies.Contains(want) || deadline.Elapsed.TotalSeconds > budget)
            {
                return bodies;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
