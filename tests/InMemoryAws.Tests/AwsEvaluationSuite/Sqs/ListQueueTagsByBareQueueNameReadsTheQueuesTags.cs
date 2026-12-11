// Translated from behavioral/sqs/check_list_queue_tags_by_bare_queue_name_reads_the_queues_tags.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.list-queue-tags-by-bare-queue-name-reads-the-queues-tags</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListQueueTagsByBareQueueNameReadsTheQueuesTags
{
    private const string Missing = "AWS.SimpleQueueService.NonExistentQueue";

    /// <summary>
    /// ListQueueTags given a queue's bare name, not its URL, reads that queue's tags, follows a tag
    /// change made through the URL, and still refuses a name no queue carries.
    /// </summary>
    [Test]
    [DisplayName("sqs.list-queue-tags-by-bare-queue-name-reads-the-queues-tags")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-tagname-");
        var created = new Dictionary<string, string> { ["sim2real"] = "list-queue-tags-by-name", ["rack"] = "east-7" };
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new(created) })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var byUrl = await TagsUntil(sqs, url, created);
        await TagsUntil(sqs, name, byUrl);

        await sqs.TagQueueAsync(new TagQueueRequest { QueueUrl = url, Tags = new() { ["rack"] = "west-2", ["bin"] = "14" } });
        var changed = new Dictionary<string, string> { ["sim2real"] = "list-queue-tags-by-name", ["rack"] = "west-2", ["bin"] = "14" };
        await TagsUntil(sqs, name, changed);

        await sqs.UntagQueueAsync(new UntagQueueRequest { QueueUrl = url, TagKeys = ["bin"] });
        await TagsUntil(sqs, name, new() { ["sim2real"] = "list-queue-tags-by-name", ["rack"] = "west-2" });

        var got = await Refusal(() => sqs.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = name + ".fifo" }));
        Ensure(got == (Missing, "The specified queue does not exist."),
            $"a bare name with a .fifo suffix no queue carries was answered {got}");
    }

    private static string Show(Dictionary<string, string> tags) =>
        "{" + string.Join(", ", tags.Select(p => $"'{p.Key}': '{p.Value}'")) + "}";

    /// <summary>(code, message) the call is refused with; a call that succeeds raises instead.</summary>
    private static async Task<(string?, string?)> Refusal<T>(Func<Task<T>> fn)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(fn);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"the call was expected to be refused but returned {answer}");
    }

    /// <summary>ListQueueTags at address read until it equals want; raises quoting the last read.</summary>
    private static async Task<Dictionary<string, string>> TagsUntil(AmazonSQSClient sqs, string address, Dictionary<string, string> want, double budgetSeconds = 30.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var got = (await sqs.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = address })).Tags ?? [];
            if (got.Count == want.Count && want.All(p => got.TryGetValue(p.Key, out var v) && v == p.Value))
            {
                return got;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"tags at '{address}' were {Show(got)} after {budgetSeconds}s, want {Show(want)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
