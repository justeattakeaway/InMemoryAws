// Translated from behavioral/sns/check_publish_by_a_target_arn_that_is_not_an_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.publish-by-a-target-arn-that-is-not-an-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishByATargetArnThatIsNotAnArnRejected
{
    private const string Label = "publish-target-not-arn";

    /// <summary>
    /// Publish whose TargetArn is not an ARN is refused with InvalidParameter before anything is
    /// sent, and the topic's subscriber receives only what a TargetArn naming the topic published.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_Publish.html
    /// </summary>
    [Test]
    [DisplayName("sns.publish-by-a-target-arn-that-is-not-an-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-tgtbad-"), Label);
        var (url, queueArn) = await CreateQueue(ctx, "sim2real-tgtbad-q-", Label, topicArn);
        await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var refused = FidelityContext.UniqueName("sim2real-tgtbad-refused-");
        var notAnArn = FidelityContext.UniqueName("sim2real-not-an-arn-");
        var got = await Refusal(() => sns.PublishAsync(new PublishRequest { TargetArn = notAnArn, Message = refused }), PublishRepr);

        // Colon-free, so it splits into a single ARN element.
        var expected = ("InvalidParameter", "Invalid parameter: TargetArn Reason: An ARN must have at least 6 elements, not 1");
        Ensure(got == expected, $"Publish with TargetArn {Py.Repr(notAnArn)} answered {Py.Repr(got)}, expected {Py.Repr(expected)}");

        var control = FidelityContext.UniqueName("sim2real-tgtbad-control-");
        var accepted = await sns.PublishAsync(new PublishRequest { TargetArn = topicArn, Message = control });
        Ensure(!string.IsNullOrEmpty(accepted.MessageId), $"Publish by the topic's own ARN returned no MessageId: {PublishRepr(accepted)}");
        var (latency, seen) = await BodiesUntil(ctx, url, control);

        // Delivery is unordered: the refused body is held absent for at least three times the
        // control's measured latency on the same wiring.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3.0 * latency))
        {
            seen.AddRange(await TakeBodies(ctx, url));
        }

        Ensure(!seen.Contains(refused), $"the refused body reached the subscriber: {Py.Repr(seen)}");
    }
}
