// Translated from behavioral/sns/check_archive_policy_with_a_key_beside_message_retention_period_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.archive-policy-with-a-key-beside-message-retention-period-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ArchivePolicyWithAKeyBesideMessageRetentionPeriodRejected
{
    private const string Check = "archive-policy-with-a-key-beside-message-retention-period-rejected";

    /// <summary>
    /// MessageRetentionPeriod is an ArchivePolicy's only member: SetTopicAttributes refuses a policy
    /// holding a second key and keeps the stored policy, while the single-key policy is applied.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/message-archiving-and-replay-topic-owner.html
    /// </summary>
    [Test]
    [DisplayName("sns.archive-policy-with-a-key-beside-message-retention-period-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-behav-sns-arckey-") + ".fifo";
        var arn = await CreateTopicNamed(ctx, name, Check, new() { ["FifoTopic"] = "true" });
        Ensure(IsArnOf(ctx, "sns", name, arn), $"CreateTopic returned {Py.Repr(arn)}");
        StopArchivingAtEnd(ctx, arn);

        Task<SetTopicAttributesResponse> SetArchivePolicy(string policy) => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = arn, AttributeName = "ArchivePolicy", AttributeValue = policy,
        });

        await SetArchivePolicy("""{"MessageRetentionPeriod": "2"}""");
        Ensure(SameJson(await ArchivePolicy(ctx, arn), """{"MessageRetentionPeriod": "2"}"""), "the single-key policy was not applied");

        var got = await Refusal(() => SetArchivePolicy("""{"MessageRetentionPeriod": "3", "ReplayLimit": "1"}"""));
        Ensure(got == ("InvalidParameter", "Invalid parameter: ArchivePolicy: JSON contains invalid field"),
            $"an ArchivePolicy with a second key gave {Py.Repr(got)}");
        var kept = await ArchivePolicy(ctx, arn);
        Ensure(SameJson(kept, """{"MessageRetentionPeriod": "2"}"""), $"the refused policy changed the stored one to {kept}");

        await SetArchivePolicy("""{"MessageRetentionPeriod": "3"}""");
        var after = await ArchivePolicy(ctx, arn);
        Ensure(SameJson(after, """{"MessageRetentionPeriod": "3"}"""),
            $"the same retention without the second key reads back as {after}");
    }

    private static async Task<string> ArchivePolicy(FidelityContext ctx, string arn) =>
        (await TopicAttributes(ctx, arn)).GetValueOrDefault("ArchivePolicy") is { Length: > 0 } policy ? policy : "{}";
}
