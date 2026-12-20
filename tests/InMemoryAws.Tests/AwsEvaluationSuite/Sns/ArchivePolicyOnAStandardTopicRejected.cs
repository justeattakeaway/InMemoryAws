// Translated from behavioral/sns/check_archive_policy_on_a_standard_topic_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.archive-policy-on-a-standard-topic-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ArchivePolicyOnAStandardTopicRejected
{
    private const string Check = "archive-policy-on-a-standard-topic-rejected";

    /// <summary><c>json.dumps({"MessageRetentionPeriod": "1"})</c>.</summary>
    private const string ArchiveRetention = """{"MessageRetentionPeriod": "1"}""";

    private static List<Tag> TopicTags => [new() { Key = "sim2real", Value = Check }];

    /// <summary>
    /// Only FIFO topics archive: a standard topic refuses ArchivePolicy at CreateTopic (creating
    /// nothing) and at SetTopicAttributes (changing nothing), while a FIFO topic accepts both calls.
    /// </summary>
    [Test]
    [DisplayName("sns.archive-policy-on-a-standard-topic-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var fifoName = FidelityContext.UniqueName("sim2real-behav-sns-archstd-f-") + ".fifo";
        var fifo = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = fifoName, Attributes = new() { ["FifoTopic"] = "true", ["ArchivePolicy"] = ArchiveRetention }, Tags = TopicTags,
        })).TopicArn;
        RegisterDelete(ctx, sns, fifo, archiving: true);
        var fifoAttrs = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = fifo })).Attributes;
        Ensure(fifoAttrs.GetValueOrDefault("ArchivePolicy") == ArchiveRetention,
            $"a FIFO topic created with an archive policy reports {Py.Repr(fifoAttrs.GetValueOrDefault("ArchivePolicy"))}");

        var refusedName = FidelityContext.UniqueName("sim2real-behav-sns-archstd-c-");
        var refusedArn = fifo[..fifo.LastIndexOf(':')] + ":" + refusedName;
        // Registered first so a create that is wrongly accepted is still deleted.
        RegisterDelete(ctx, sns, refusedArn, archiving: false);
        var got = await Refusal(() => sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = refusedName, Attributes = new() { ["ArchivePolicy"] = ArchiveRetention }, Tags = TopicTags,
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Attributes Reason: Unknown attribute ArchivePolicy"),
            $"CreateTopic of a standard topic with an archive policy gave {Py.Repr(got)}");
        got = await Refusal(() => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = refusedArn }));
        Ensure(got == ("NotFound", "Topic does not exist"),
            $"the refused CreateTopic must create no topic; reading it gave {Py.Repr(got)}");

        var standard = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-sns-archstd-s-"), Tags = TopicTags,
        })).TopicArn;
        RegisterDelete(ctx, sns, standard, archiving: false);
        got = await Refusal(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = standard, AttributeName = "ArchivePolicy", AttributeValue = ArchiveRetention,
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: AttributeName"),
            $"SetTopicAttributes ArchivePolicy on a standard topic gave {Py.Repr(got)}");
        var stdAttrs = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = standard })).Attributes;
        var leaked = new[] { "ArchivePolicy", "BeginningArchiveTime" }.Where(stdAttrs.ContainsKey).Order(StringComparer.Ordinal).ToList();
        Ensure(leaked.Count == 0, $"the refused SetTopicAttributes left archive attributes {Py.Repr(leaked)}");

        // The legal neighbour: the identical SetTopicAttributes on a FIFO topic is accepted.
        var plainFifo = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-behav-sns-archstd-p-") + ".fifo",
            Attributes = new() { ["FifoTopic"] = "true" }, Tags = TopicTags,
        })).TopicArn;
        RegisterDelete(ctx, sns, plainFifo, archiving: true);
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = plainFifo, AttributeName = "ArchivePolicy", AttributeValue = ArchiveRetention,
        });
        var stored = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = plainFifo })).Attributes
            .GetValueOrDefault("ArchivePolicy");
        Ensure(stored == ArchiveRetention, $"the FIFO topic stored archive policy {Py.Repr(stored)}, expected {Py.Repr(ArchiveRetention)}");
    }

    /// <summary>Register the topic's delete; an archiving topic has its policy cleared first.</summary>
    private static void RegisterDelete(FidelityContext ctx, AmazonSimpleNotificationServiceClient sns, string arn, bool archiving) =>
        ctx.OnCleanup(async () =>
        {
            if (archiving)
            {
                await Teardown(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
                {
                    TopicArn = arn, AttributeName = "ArchivePolicy", AttributeValue = "{}",
                }), "NotFound")();
            }

            await Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound")();
        });
}
