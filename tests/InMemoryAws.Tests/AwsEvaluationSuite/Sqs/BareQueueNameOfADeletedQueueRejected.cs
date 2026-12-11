// Translated from behavioral/sqs/check_bare_queue_name_of_a_deleted_queue_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.bare-queue-name-of-a-deleted-queue-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BareQueueNameOfADeletedQueueRejected
{
    private const string Missing = "AWS.SimpleQueueService.NonExistentQueue";
    private static readonly (string, string) Gone = (Missing, "The specified queue does not exist.");

    /// <summary>
    /// A bare queue name addresses its live queue, and once the queue is deleted SendMessage,
    /// ListQueueTags and GetQueueUrl by that name and ReceiveMessage at its URL are each refused
    /// with NonExistentQueue.
    /// </summary>
    [Test]
    [DisplayName("sqs.bare-queue-name-of-a-deleted-queue-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-goneq-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Tags = new() { ["sim2real"] = "deleted-bare-name" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var sent = (await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = name, MessageBody = "ticket 88 by name" })).MessageId;
        var deadline = FidelityTime.StartNew();
        List<Message> msgs = [];
        while (msgs.Count == 0)
        {
            msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = 2 })).Messages ?? [];
            Ensure(msgs.Count > 0 || deadline.Elapsed < TimeSpan.FromSeconds(40), "the message sent by name never reached the URL");
        }

        Ensure(msgs[0].MessageId == sent && msgs[0].Body == "ticket 88 by name",
            $"the URL received '{msgs[0].MessageId}' '{msgs[0].Body}', sent '{sent}'");

        var tagsDeadline = FidelityTime.StartNew();
        var liveTags = (await sqs.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = name })).Tags ?? [];
        while (!(liveTags.Count == 1 && liveTags.GetValueOrDefault("sim2real") == "deleted-bare-name"))
        {
            Ensure(tagsDeadline.Elapsed < TimeSpan.FromSeconds(30),
                $"ListQueueTags by the live name read {{{string.Join(", ", liveTags.Select(p => $"'{p.Key}': '{p.Value}'"))}}}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            liveTags = (await sqs.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = name })).Tags ?? [];
        }

        var resolved = (await sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name })).QueueUrl;
        Ensure(resolved == url, $"GetQueueUrl for the live queue's name returned '{resolved}', not '{url}'");

        await sqs.DeleteQueueAsync(url);
        var got = await RefusedEventually(() => sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = name, MessageBody = "after delete" }));
        Ensure(got == Gone, $"SendMessage by the deleted queue's name was answered {got}");

        got = await RefusedEventually(() => sqs.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = name }));
        Ensure(got == Gone, $"ListQueueTags by the deleted queue's name was answered {got}");
        got = await RefusedEventually(() => sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name }));
        Ensure(got == Gone, $"GetQueueUrl for the deleted queue's name was answered {got}");
        got = await RefusedEventually(() => sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, WaitTimeSeconds = 0 }));
        Ensure(got == Gone, $"ReceiveMessage at the deleted queue's URL was answered {got}");
    }

    /// <summary>Repeat fn until it is refused (a delete settles); raises if it keeps succeeding.</summary>
    private static async Task<(string?, string?)> RefusedEventually<T>(Func<Task<T>> fn, double budgetSeconds = 90.0)
        where T : class
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var (_, error) = await FidelityContext.Capture(fn);
            if (error is not null)
            {
                return (error.Code, error.Message);
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"the deleted queue still accepted calls by name after {budgetSeconds}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
