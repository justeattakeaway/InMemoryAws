// Translated from behavioral/sqs/check_tag_keys_differing_only_in_case_are_distinct_tags.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.tag-keys-differing-only-in-case-are-distinct-tags</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagKeysDifferingOnlyInCaseAreDistinctTags
{
    private const string Check = "tag-keys-differing-only-in-case-are-distinct-tags";

    /// <summary>
    /// Queue tag keys are case-sensitive: keys differing only in case coexist, untagging one
    /// leaves the others, and only an identical key overwrites a value.
    /// </summary>
    [Test]
    [DisplayName("sqs.tag-keys-differing-only-in-case-are-distinct-tags")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-tagcase-"),
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        await sqs.TagQueueAsync(new TagQueueRequest { QueueUrl = url, Tags = new() { ["Stage"] = "title", ["stage"] = "lower", ["STAGE"] = "upper" } });
        await TagsBecome(sqs, url, new() { ["sim2real"] = Check, ["Stage"] = "title", ["stage"] = "lower", ["STAGE"] = "upper" }, ctx);

        await sqs.UntagQueueAsync(new UntagQueueRequest { QueueUrl = url, TagKeys = ["stage"] });
        await TagsBecome(sqs, url, new() { ["sim2real"] = Check, ["Stage"] = "title", ["STAGE"] = "upper" }, ctx);

        await sqs.TagQueueAsync(new TagQueueRequest { QueueUrl = url, Tags = new() { ["Stage"] = "replaced" } });
        var final = await TagsBecome(sqs, url, new() { ["sim2real"] = Check, ["Stage"] = "replaced", ["STAGE"] = "upper" }, ctx);
        Ensure(final["STAGE"] == "upper",
            $"overwriting 'Stage' changed the differently cased 'STAGE' to '{final["STAGE"]}'");
    }

    private static string Show(Dictionary<string, string> tags) =>
        "{" + string.Join(", ", tags.Select(p => $"'{p.Key}': '{p.Value}'")) + "}";

    /// <summary>Poll ListQueueTags until it equals want; raise quoting the last read otherwise.</summary>
    private static async Task<Dictionary<string, string>> TagsBecome(AmazonSQSClient sqs, string url, Dictionary<string, string> want, FidelityContext ctx)
    {
        var deadline = TimeSpan.FromSeconds(Math.Min(60.0, Math.Max(5.0, ctx.TimeLeftSeconds - 10.0)));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = (await sqs.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = url })).Tags ?? [];
            if (got.Count == want.Count && want.All(p => got.TryGetValue(p.Key, out var v) && v == p.Value))
            {
                return got;
            }

            if (clock.Elapsed > deadline)
            {
                throw Fail($"queue tags never became {Show(want)}; last read {Show(got)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
