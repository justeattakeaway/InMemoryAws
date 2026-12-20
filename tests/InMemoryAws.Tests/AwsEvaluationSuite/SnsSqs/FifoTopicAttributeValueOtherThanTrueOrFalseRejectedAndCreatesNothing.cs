// Translated from behavioral/sns__sqs/check_fifo_topic_attribute_value_other_than_true_or_false_rejected_and_creates_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.fifo-topic-attribute-value-other-than-true-or-false-rejected-and-creates-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoTopicAttributeValueOtherThanTrueOrFalseRejectedAndCreatesNothing
{
    /// <summary>
    /// CreateTopic refuses a FifoTopic value that is neither true nor false and creates no topic,
    /// while the same .fifo name with FifoTopic true creates a FIFO topic that delivers to a FIFO queue.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.fifo-topic-attribute-value-other-than-true-or-false-rejected-and-creates-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        // Positive control on a sibling name: FifoTopic "true" creates a FIFO topic.
        var controlName = FidelityContext.UniqueName("sim2real-xsvc-fvctl-") + ".fifo";
        var controlArn = await Topic(ctx, controlName, "true");
        Ensure((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = controlArn })).Attributes?.GetValueOrDefault("FifoTopic") == "true",
            "the control topic does not read back FifoTopic true");
        var arnPrefix = controlArn[..^controlName.Length];

        var name = FidelityContext.UniqueName("sim2real-xsvc-fvbad-") + ".fifo";
        // A word and a digit: neither is read as a boolean, and each refusal creates nothing.
        foreach (var bad in new[] { "yes", "1" })
        {
            var got = await Refused(
                () => sns.CreateTopicAsync(new CreateTopicRequest
                {
                    Name = name, Attributes = new() { ["FifoTopic"] = bad }, Tags = [new() { Key = "sim2real", Value = name }],
                }),
                r => ctx.OnCleanup(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = r.TopicArn })),
                r => $"{{'TopicArn': {Py.Repr(r.TopicArn)}}}");
            Ensure(got == ("InvalidParameter", "Invalid parameter: Attributes Reason: FifoTopic: " +
                                               $"Invalid value [{bad}]. Must be true or false."),
                $"FifoTopic {Py.Repr(bad)} was answered {Py.Repr(got)}");

            var missing = await Refused(
                () => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arnPrefix + name }),
                _ => { },
                r => Py.Repr(r.Attributes));
            Ensure(missing == ("NotFound", "Topic does not exist"),
                $"the name refused with {Py.Repr(bad)} read back {Py.Repr(missing)}, expected it never created");
        }

        // The identical name with the legal value creates a working FIFO topic.
        var topicArn = await Topic(ctx, name, "true");
        Ensure(topicArn == arnPrefix + name, $"the topic's ARN ends {Py.Repr(topicArn[^(name.Length + 1)..])}");
        var (url, queueArn) = await FifoQueue(ctx);
        await AllowTopic(ctx, url, queueArn, topicArn);
        await Subscribe(ctx, topicArn, queueArn);
        await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = "after-the-legal-value", MessageGroupId = "g1", MessageDeduplicationId = "d1",
        });
        var msg = await OneMessage(ctx, url);
        var envelope = JsonNode.Parse(msg.Body)!;
        var seen = ((string?)envelope["Message"], msg.Attributes?.GetValueOrDefault("MessageGroupId"));
        Ensure(seen == ("after-the-legal-value", "g1"),
            $"the FIFO queue received {Py.Repr(((string?)envelope["Message"], msg.Attributes))}");
    }

    /// <summary>(code, message) of the error <paramref name="fn"/> raises; a success runs <paramref name="undo"/> and fails.</summary>
    private static async Task<(string? Code, string? Message)> Refused<T>(Func<Task<T>> fn, Action<T> undo, Func<T, string> repr)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is null)
        {
            undo(result!);
            throw Fail($"expected CreateTopic to be refused, but it succeeded: {repr(result!)}");
        }

        return (error.Code, error.Message ?? "");
    }

    private static async Task<string> Topic(FidelityContext ctx, string name, string fifoValue)
    {
        var sns = ctx.Sns;
        var arn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Attributes = new() { ["FifoTopic"] = fifoValue }, Tags = [new() { Key = "sim2real", Value = name }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound"));
        return arn;
    }

    private static async Task<(string Url, string Arn)> FifoQueue(FidelityContext ctx)
    {
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-xsvc-fvq-") + ".fifo";
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Attributes = new() { ["FifoQueue"] = "true" }, Tags = new() { ["sim2real"] = name },
        })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        return (url, await QueueArn(ctx, url));
    }

    private static async Task<Message> OneMessage(FidelityContext ctx, string url, double budgetS = 90.0)
    {
        var sqs = ctx.Sqs;
        var deadline = FidelityTime.StartNew();
        while (true)
        {
#pragma warning disable CS0618 // The check deliberately uses the legacy AttributeNames parameter.
            var batch = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 1, WaitTimeSeconds = 2, AttributeNames = ["MessageGroupId"],
            })).Messages ?? [];
#pragma warning restore CS0618
            if (batch.Count > 0)
            {
                await sqs.DeleteMessageAsync(url, batch[0].ReceiptHandle);
                return batch[0];
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"no notification reached the FIFO queue in {budgetS:0}s");
            }
        }
    }
}
