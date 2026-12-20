// Translated from behavioral/sns/check_topic_policy_over_30_kib_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-policy-over-30-kib-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicPolicyOver30KibRejected
{
    private const string Check = "topic-policy-over-30-kib-rejected";

    private const int PolicyBytes = 30 * 1024;

    private const int Chunk = 512;

    /// <summary>
    /// SetTopicAttributes stores a one-statement Deny policy for Principal * of exactly 30 KiB
    /// byte for byte and refuses the same shape one byte larger as too large, leaving the stored
    /// policy in place.
    /// </summary>
    [Test]
    [DisplayName("sns.topic-policy-over-30-kib-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-sns-polsize-");
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));

        var atLimit = PolicyOf(topicArn, PolicyBytes);
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = topicArn, AttributeName = "Policy", AttributeValue = atLimit });
        var kept = await Stored(sns, topicArn);
        Ensure(kept == atLimit,
            $"the {PolicyBytes}-byte policy was stored as different text of " +
            $"{Encoding.UTF8.GetByteCount(kept)} bytes");

        var over = PolicyOf(topicArn, PolicyBytes + 1);
        var got = await Refusal(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topicArn, AttributeName = "Policy", AttributeValue = over,
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Policy is too large"),
            $"a {PolicyBytes + 1}-byte policy gave {Py.Repr(got)}");
        var after = await Stored(sns, topicArn);
        Ensure(after == kept,
            $"the refused policy changed the stored one: {Encoding.UTF8.GetByteCount(kept)} bytes before, " +
            $"{Encoding.UTF8.GetByteCount(after)} after");
    }

    /// <summary>
    /// A compact one-statement Deny policy of exactly <paramref name="size"/> UTF-8 bytes. The bulk is
    /// a list of principal-tag values, so the statement only denies tagged callers.
    /// </summary>
    private static string PolicyOf(string topicArn, int size) =>
        SizedDenyPolicy(topicArn, size, "DenyPublishFromReleases", "sns:Publish", "release", 'r', Chunk);

    private static async Task<string> Stored(AmazonSimpleNotificationServiceClient sns, string topicArn) =>
        (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topicArn })).Attributes["Policy"];
}
