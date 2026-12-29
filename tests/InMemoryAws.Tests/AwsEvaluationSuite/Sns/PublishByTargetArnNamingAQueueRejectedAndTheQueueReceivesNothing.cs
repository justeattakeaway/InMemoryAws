// Translated from behavioral/sns/check_publish_by_target_arn_naming_a_queue_rejected_and_the_queue_receives_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.publish-by-target-arn-naming-a-queue-rejected-and-the-queue-receives-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishByTargetArnNamingAQueueRejectedAndTheQueueReceivesNothing
{
    private const string Label = "publish-target-arn-queue";

    /// <summary>
    /// Publish whose TargetArn names an SQS queue rather than a topic or endpoint is refused,
    /// and that queue receives nothing, though a TargetArn naming its topic reaches it.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_Publish.html
    /// </summary>
    [Test]
    [DisplayName("sns.publish-by-target-arn-naming-a-queue-rejected-and-the-queue-receives-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-tgtq-"), Label);
        var (url, queueArn) = await CreateQueue(ctx, "sim2real-tgtq-q-", Label, topicArn);
        await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var control = FidelityContext.UniqueName("sim2real-tgtq-control-");
        await sns.PublishAsync(new PublishRequest { TargetArn = topicArn, Message = control });
        var (latency, _) = await BodiesUntil(ctx, url, control);

        var refused = FidelityContext.UniqueName("sim2real-tgtq-refused-");
        var got = await Refusal(() => sns.PublishAsync(new PublishRequest { TargetArn = queueArn, Message = refused }), PublishRepr);
        var expected = ("InvalidParameter", "Invalid parameter: TargetArn");
        Ensure(got == expected, $"Publish with a queue as TargetArn answered {Py.Repr(got)}, expected {Py.Repr(expected)}");

        var hold = FidelityTime.StartNew();
        var late = new List<string>();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3.0 * latency))
        {
            late.AddRange(await TakeBodies(ctx, url));
        }

        Ensure(!late.Contains(refused), $"the refused body reached the queue anyway: {Py.Repr(late)}");

        await sns.PublishAsync(new PublishRequest { TargetArn = topicArn, Message = refused });
        await BodiesUntil(ctx, url, refused);
    }
}
