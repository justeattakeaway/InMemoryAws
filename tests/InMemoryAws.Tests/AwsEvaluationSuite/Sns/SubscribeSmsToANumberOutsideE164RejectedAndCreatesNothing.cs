// Translated from behavioral/sns/check_subscribe_sms_to_a_number_outside_e164_rejected_and_creates_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.subscribe-sms-to-a-number-outside-e164-rejected-and-creates-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class SubscribeSmsToANumberOutsideE164RejectedAndCreatesNothing
{
    private const string Mailbox = "success@simulator.amazonses.com";

    // Letters where digits belong, so no reading of it is a dialable number.
    private const string NotE164 = "sim2real-not-a-number";

    /// <summary>
    /// Subscribe with the sms protocol and an endpoint that is not an E.164 number is refused
    /// with InvalidParameter and lists nothing, while the same topic accepts another subscriber.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_Subscribe.html
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sms_sending-overview.html
    /// </summary>
    [Test]
    [DisplayName("sns.subscribe-sms-to-a-number-outside-e164-rejected-and-creates-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        // Deleting the topic also removes any subscription under it, pending or not.
        var topicArn = await CreateTopic(ctx, "sim2real-subsms-", "subscribe-sms-e164");

        var got = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest { TopicArn = topicArn, Protocol = "sms", Endpoint = NotE164 }));
        var expected = ("InvalidParameter", $"Invalid SMS endpoint: {NotE164}");
        Ensure(got == expected, $"Subscribe sms {Py.Repr(NotE164)} answered {Py.Repr(got)}, expected {Py.Repr(expected)}");

        var accepted = await sns.SubscribeAsync(new SubscribeRequest { TopicArn = topicArn, Protocol = "email", Endpoint = Mailbox });
        Ensure(accepted.SubscriptionArn == "pending confirmation",
            $"the control subscriber was answered {Py.Repr(accepted.SubscriptionArn)}, expected 'pending confirmation'");

        var budget = BoundedWait(ctx, floor: 10.0, cap: 60.0, reserve: 30.0);
        var started = FidelityTime.StartNew();
        var rows = await Listed(ctx, topicArn);
        while (rows.Count == 0)
        {
            if (started.Elapsed.TotalSeconds > budget)
            {
                throw Fail("the control subscription never listed under its topic");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            rows = await Listed(ctx, topicArn);
        }

        Ensure(rows.SequenceEqual([("email", Mailbox)]),
            $"the topic lists {Py.Repr(rows)}; expected only the control subscriber and no sms endpoint");
    }

    /// <summary>Every (Protocol, Endpoint) listed under the topic, all pages.</summary>
    private static async Task<List<(string Protocol, string Endpoint)>> Listed(FidelityContext ctx, string topicArn) =>
        (await ByTopic(ctx, topicArn)).Select(s => (s.Protocol, s.Endpoint)).ToList();
}
