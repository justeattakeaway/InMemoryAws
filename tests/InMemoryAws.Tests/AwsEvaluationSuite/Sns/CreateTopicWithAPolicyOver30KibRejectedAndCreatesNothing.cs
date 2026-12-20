// Translated from behavioral/sns/check_create_topic_with_a_policy_over_30_kib_rejected_and_creates_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.create-topic-with-a-policy-over-30-kib-rejected-and-creates-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTopicWithAPolicyOver30KibRejectedAndCreatesNothing
{
    private const string Check = "create-topic-with-a-policy-over-30-kib-rejected-and-creates-nothing";

    private const int AcceptedBytes = 30 * 1024;

    private const int RefusedBytes = AcceptedBytes + 1;

    private const int Pad = 400;

    /// <summary>
    /// CreateTopic given a one-statement Deny policy for Principal * one byte over 30 KiB is
    /// refused as too large and creates no topic, while the same name with that policy shape at
    /// exactly 30 KiB creates the topic holding it byte for byte.
    /// </summary>
    [Test]
    [DisplayName("sns.create-topic-with-a-policy-over-30-kib-rejected-and-creates-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        // A plain topic first, so the refused topic's ARN can be named in its own policy.
        var anchor = FidelityContext.UniqueName("sim2real-sns-cpol-anchor-");
        var anchorArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = anchor, Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = anchorArn }), "NotFound"));
        var prefix = anchorArn[..anchorArn.LastIndexOf(':')];

        var refusedName = FidelityContext.UniqueName("sim2real-sns-cpol-big-");
        var refusedArn = $"{prefix}:{refusedName}";
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = refusedArn }), "NotFound"));

        var got = await Refusal(() => sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = refusedName,
            Attributes = new() { ["Policy"] = SizedPolicy(refusedArn, RefusedBytes) },
            Tags = [new() { Key = "sim2real", Value = Check }],
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Attributes Reason: Policy is too large"),
            $"CreateTopic with a {RefusedBytes}-byte policy gave {Py.Repr(got)}");
        var absent = await Refusal(() => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = refusedArn }));
        Ensure(absent == ("NotFound", "Topic does not exist"),
            $"after the refused CreateTopic, reading its topic gave {Py.Repr(absent)}");

        var sent = SizedPolicy(refusedArn, AcceptedBytes);
        var made = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = refusedName, Attributes = new() { ["Policy"] = sent }, Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        Ensure(made == refusedArn, $"the accepted CreateTopic answered a different ARN ({made.Length} chars)");
        var kept = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = made })).Attributes["Policy"];
        Ensure(kept == sent,
            $"the {AcceptedBytes}-byte policy was stored as a different document of " +
            $"{Encoding.UTF8.GetByteCount(kept)} bytes");
    }

    /// <summary>
    /// A compact one-statement Deny policy of exactly <paramref name="size"/> UTF-8 bytes. The bulk is
    /// a list of principal-tag values, kept above one item so it is stored as a list.
    /// </summary>
    private static string SizedPolicy(string topicArn, int size) =>
        SizedDenyPolicy(topicArn, size, "NoSubscribeFromStages", "sns:Subscribe", "stage", 'x', Pad, id: "SizedCreatePolicy");
}
