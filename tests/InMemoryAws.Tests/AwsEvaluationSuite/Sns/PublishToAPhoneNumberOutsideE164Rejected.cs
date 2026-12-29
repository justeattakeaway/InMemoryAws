// Translated from behavioral/sns/check_publish_to_a_phone_number_outside_e164_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.publish-to-a-phone-number-outside-e164-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublishToAPhoneNumberOutsideE164Rejected
{
    private const string Label = "publish-phone-e164";

    // Values that no E.164 reading can turn into a dialable number.
    private static readonly string[] NotE164 = ["sim2real-not-a-number", "+1206555O142"];

    /// <summary>
    /// Publish to a PhoneNumber that is not in E.164 form is refused with InvalidParameter,
    /// while the same Publish addressed to a topic is accepted and delivered.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_Publish.html
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sms_sending-overview.html
    /// </summary>
    [Test]
    [DisplayName("sns.publish-to-a-phone-number-outside-e164-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-e164-"), Label);
        var (url, queueArn) = await CreateQueue(ctx, "sim2real-e164-q-", Label, topicArn);
        await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var body = FidelityContext.UniqueName("sim2real-e164-body-");
        var accepted = await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = body });
        Ensure(!string.IsNullOrEmpty(accepted.MessageId), $"Publish to the topic returned no MessageId: {PublishRepr(accepted)}");
        var (latency, seen) = await BodiesUntil(ctx, url, body);

        var refused = FidelityContext.UniqueName("sim2real-e164-refused-");
        foreach (var number in NotE164)
        {
            var got = await Refusal(() => sns.PublishAsync(new PublishRequest { PhoneNumber = number, Message = refused }), PublishRepr);
            var expected = ("InvalidParameter", $"Invalid parameter: PhoneNumber Reason: {number} is not valid to publish to");
            Ensure(got == expected, $"Publish to PhoneNumber {Py.Repr(number)} answered {Py.Repr(got)}, expected {Py.Repr(expected)}");
        }

        // Delivery is unordered: the refused body is held absent for at least three times the
        // control's measured latency on the same wiring.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3.0 * latency))
        {
            seen.AddRange(await TakeBodies(ctx, url));
        }

        Ensure(!seen.Contains(refused), $"a refused PhoneNumber publish reached the topic's subscriber: {Py.Repr(SortedSet(seen))}");
    }
}
