// Translated from behavioral/sqs/check_account_relative_queue_path_sends_receives_and_deletes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.account-relative-queue-path-sends-receives-and-deletes</summary>
[Category("AwsEvaluationSuite")]
public sealed class AccountRelativeQueuePathSendsReceivesAndDeletes
{
    /// <summary>
    /// A QueueUrl of just "&lt;account&gt;/&lt;name&gt;", with or without a leading slash, addresses the queue:
    /// sends land in it, receives read from it and its receipt handles delete those messages.
    /// </summary>
    [Test]
    [DisplayName("sqs.account-relative-queue-path-sends-receives-and-deletes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-relpath-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name, Tags = new() { ["sim2real"] = "relative-queue-path" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var relative = $"{ctx.Account}/{name}";
        var rooted = $"/{ctx.Account}/{name}";
        var sent = new HashSet<string>
        {
            (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = relative, MessageBody = "crate 31 via relative path" })).MessageId,
            (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = rooted, MessageBody = "crate 32 via rooted path" })).MessageId,
        };

        var received = await Collect(sqs, relative, 2);
        var got = received.ToDictionary(m => m.MessageId, m => m.Body);
        Ensure(got.Keys.ToHashSet().SetEquals(sent),
            $"received ids [{string.Join(", ", got.Keys.Order(StringComparer.Ordinal))}] differ from the sent ids [{string.Join(", ", sent.Order(StringComparer.Ordinal))}]");
        var bodies = got.Values.Order(StringComparer.Ordinal).ToList();
        Ensure(bodies.SequenceEqual(["crate 31 via relative path", "crate 32 via rooted path"]),
            $"bodies received through the relative path: [{string.Join(", ", bodies)}]");

        foreach (var msg in received)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = rooted, ReceiptHandle = msg.ReceiptHandle });
        }

        var attrs = await DepthUntilEmpty(sqs, url);
        Ensure(attrs["ApproximateNumberOfMessagesNotVisible"] == "0",
            $"deletes through the rooted path left in-flight messages: {Show(attrs)}");
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = relative, AttributeNames = ["QueueArn"] })).Attributes;
        var want = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes;
        Ensure(Show(arn) == Show(want), $"the relative path read queue {Show(arn)}, the URL reads {Show(want)}");
    }

    /// <summary>Messages received at ``address`` until ``count`` distinct ones arrived; raises otherwise.</summary>
    private static async Task<List<Message>> Collect(AmazonSQSClient sqs, string address, int count, double budgetS = 40.0)
    {
        var deadline = FidelityTime.StartNew();
        var seen = new Dictionary<string, Message>(StringComparer.Ordinal);
        while (seen.Count < count)
        {
            var reply = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = address, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, VisibilityTimeout = 60,
            });
            foreach (var msg in reply.Messages ?? [])
            {
                seen[msg.MessageId] = msg;
            }

            if (seen.Count < count && deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"{seen.Count} of {count} messages arrived at '{address}'");
            }
        }

        return [.. seen.Values];
    }

    /// <summary>Queue depth counters read until visible and in-flight are both 0; raises with the last.</summary>
    private static async Task<Dictionary<string, string>> DepthUntilEmpty(AmazonSQSClient sqs, string url, double budgetS = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        List<string> names = ["ApproximateNumberOfMessages", "ApproximateNumberOfMessagesNotVisible"];
        while (true)
        {
            var attrs = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = names })).Attributes;
            if (names.All(n => attrs[n] == "0"))
            {
                return attrs;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"queue still holds messages after {budgetS}s: {Show(attrs)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static string Show(Dictionary<string, string> attrs) =>
        "{" + string.Join(", ", attrs.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"'{kv.Key}': '{kv.Value}'")) + "}";
}
