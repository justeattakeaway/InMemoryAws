// Translated from behavioral/sns/check_subscribe_email_with_a_malformed_address_rejected_and_creates_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.subscribe-email-with-a-malformed-address-rejected-and-creates-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class SubscribeEmailWithAMalformedAddressRejectedAndCreatesNothing
{
    private const string Mailbox = "success@simulator.amazonses.com";

    // No "@", so no reading of it names a mailbox.
    private const string Malformed = "sim2real-not-a-mailbox";

    /// <summary>
    /// Subscribe with the email protocol and an endpoint that is not an address is refused with
    /// InvalidParameter and lists nothing, while a well-formed address is accepted as pending.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_Subscribe.html
    /// </summary>
    [Test]
    [DisplayName("sns.subscribe-email-with-a-malformed-address-rejected-and-creates-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        // Deleting the topic also removes a subscription still pending confirmation.
        var topicArn = await CreateTopic(ctx, "sim2real-submail-", "subscribe-email-malformed");

        var got = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest { TopicArn = topicArn, Protocol = "email", Endpoint = Malformed }));
        var expected = ("InvalidParameter", "Invalid parameter: Email address");
        Ensure(got == expected, $"Subscribe email {Py.Repr(Malformed)} answered {Py.Repr(got)}, expected {Py.Repr(expected)}");

        var accepted = await sns.SubscribeAsync(new SubscribeRequest { TopicArn = topicArn, Protocol = "email", Endpoint = Mailbox });
        Ensure(accepted.SubscriptionArn == "pending confirmation",
            $"a well-formed address was answered {Py.Repr(accepted.SubscriptionArn)}, expected 'pending confirmation'");

        var budget = BoundedWait(ctx, floor: 10.0, cap: 60.0, reserve: 30.0);
        var started = FidelityTime.StartNew();
        var rows = await Endpoints(ctx, topicArn);
        while (rows.Count == 0)
        {
            if (started.Elapsed.TotalSeconds > budget)
            {
                throw Fail("the accepted email subscription never listed under its topic");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            rows = await Endpoints(ctx, topicArn);
        }

        Ensure(rows.SequenceEqual([("email", Mailbox, "PendingConfirmation")]),
            $"the topic lists {Py.Repr(rows)}; expected only the accepted address, pending");
    }

    /// <summary>Every (Protocol, Endpoint, SubscriptionArn) listed under the topic, all pages.</summary>
    private static async Task<List<(string Protocol, string Endpoint, string Arn)>> Endpoints(FidelityContext ctx, string topicArn) =>
        (await ByTopic(ctx, topicArn)).Select(s => (s.Protocol, s.Endpoint, s.SubscriptionArn)).ToList();
}
