// Translated from behavioral/sqs/check_create_queue_with_fifty_one_tags_creates_nothing_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.create-queue-with-fifty-one-tags-creates-nothing-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateQueueWithFiftyOneTagsCreatesNothingRejected
{
    private const string Check = "create-queue-with-fifty-one-tags-creates-nothing-rejected";
    private const int Limit = 50;
    private const string MissingCode = "AWS.SimpleQueueService.NonExistentQueue";
    private const string MissingMsg = "The specified queue does not exist.";

    /// <summary>
    /// CreateQueue accepts 50 tags and refuses 51 without creating the queue or reserving its name;
    /// the refused name then creates with 50 tags.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/SQSDeveloperGuide/sqs-queue-tags.html
    /// </summary>
    [Test]
    [DisplayName("sqs.create-queue-with-fifty-one-tags-creates-nothing-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;

        var atLimit = FidelityContext.UniqueName("sim2real-behav-tag50-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = atLimit, Tags = TagSet(Limit) })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(url), MissingCode));
        var listed = (await sqs.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = url })).Tags ?? [];
        Ensure(SameTags(listed, TagSet(Limit)), $"positive control: a queue created with {Limit} tags lists {listed.Count} tags");

        var over = FidelityContext.UniqueName("sim2real-behav-tag51-");
        var (made, err) = await FidelityContext.Capture(() => sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = over, Tags = TagSet(Limit + 1) }));
        if (err is null)
        {
            ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(made!.QueueUrl), MissingCode));
            throw Fail($"CreateQueue with {Limit + 1} tags succeeded: {made!.QueueUrl}");
        }

        var want = ("InvalidParameterValue", $"Too many tags added for queue {over}.");
        Ensure((err.Code, err.Message) == want, $"CreateQueue with {Limit + 1} tags gave {err}");

        var missing = await SqsFidelity.Refusal(() => sqs.GetQueueUrlAsync(over));
        Ensure(missing == (MissingCode, MissingMsg), $"GetQueueUrl of the refused name gave {missing}");

        var retry = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = over, Tags = TagSet(Limit) })).QueueUrl;
        ctx.OnCleanup(SqsFidelity.Teardown(() => sqs.DeleteQueueAsync(retry), MissingCode));
        Ensure((await sqs.GetQueueUrlAsync(over)).QueueUrl == retry, "GetQueueUrl of the re-created name does not return the URL CreateQueue answered");
        var retagged = (await sqs.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = retry })).Tags ?? [];
        Ensure(SameTags(retagged, TagSet(Limit)), $"the name created after the refusal lists {retagged.Count} tags, expected {Limit}");
    }

    private static Dictionary<string, string> TagSet(int count)
    {
        var tagset = Enumerable.Range(0, count - 1).ToDictionary(i => $"k{i:00}", i => $"v{i:00}");
        tagset["sim2real"] = Check;
        return tagset;
    }

    private static bool SameTags(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);
}
