// Translated from behavioral/sns/check_email_subscription_with_raw_message_delivery_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.email-subscription-with-raw-message-delivery-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class EmailSubscriptionWithRawMessageDeliveryRejected
{
    private const string Label = "sns-email-raw-delivery";

    private const string Mailbox = "success@simulator.amazonses.com";

    private static readonly string[] Protocols = ["email", "email-json"];

    private static readonly string[] Flags = ["true", "false"];

    /// <summary>
    /// Subscribe refuses RawMessageDelivery for the email and email-json protocols with
    /// InvalidParameter, whether true or false, and creates nothing; without it the email pends.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/sns-large-payload-raw-message-delivery.html
    /// </summary>
    [Test]
    [DisplayName("sns.email-subscription-with-raw-message-delivery-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        // Deleting the topic also removes its pending email subscriptions, which cannot be unsubscribed.
        var topicArn = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-sns-emailraw-"), Label);

        foreach (var protocol in Protocols)
        {
            foreach (var flag in Flags)
            {
                var got = await Refusal(() => sns.SubscribeAsync(new SubscribeRequest
                {
                    TopicArn = topicArn, Protocol = protocol, Endpoint = Mailbox,
                    Attributes = new() { ["RawMessageDelivery"] = flag }, ReturnSubscriptionArn = true,
                }));
                var want = ("InvalidParameter", $"Invalid parameter: Attributes Reason: Delivery protocol [{protocol}] does not support raw message delivery.");
                Ensure(got == want, $"{protocol} with RawMessageDelivery={Py.Repr(flag)}: expected {Py.Repr(want)}, got {Py.Repr(got)}");
            }
        }

        Ensure((await EmailRows(ctx, topicArn, 0)).Count == 0, "a refused subscribe left a subscription");

        var pending = (await sns.SubscribeAsync(new SubscribeRequest { TopicArn = topicArn, Protocol = "email", Endpoint = Mailbox })).SubscriptionArn;
        Ensure(pending == "pending confirmation",
            $"an email subscribe without the attribute must pend, got SubscriptionArn {Py.Repr(pending)}");
        var listed = (await EmailRows(ctx, topicArn, 1)).Select(r => (r.Protocol, r.Endpoint, r.SubscriptionArn)).ToList();
        Ensure(listed.SequenceEqual([("email", Mailbox, "PendingConfirmation")]),
            $"the topic must list exactly the one pending email subscription, got {Py.Repr(listed)}");
    }

    /// <summary>The topic's email-family subscriptions, polled until <paramref name="want"/> rows are listed.</summary>
    private static async Task<List<Subscription>> EmailRows(FidelityContext ctx, string topicArn, int want)
    {
        var budget = Within(ctx, 10.0, 60.0, 30.0);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var rows = (await ByTopic(ctx, topicArn)).Where(s => s.Protocol.StartsWith("email", StringComparison.Ordinal)).ToList();
            if (rows.Count >= want || Past(clock, budget))
            {
                return rows;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }
}
