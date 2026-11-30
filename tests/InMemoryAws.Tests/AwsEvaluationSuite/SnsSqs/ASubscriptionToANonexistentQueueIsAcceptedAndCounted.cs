// Translated from behavioral/sns__sqs/check_a_subscription_to_a_nonexistent_queue_is_accepted_and_counted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.a-subscription-to-a-nonexistent-queue-is-accepted-and-counted</summary>
[Category("AwsEvaluationSuite")]
public sealed class ASubscriptionToANonexistentQueueIsAcceptedAndCounted
{
    /// <summary>
    /// SNS does not resolve an SQS endpoint at subscribe time: an ARN naming no queue becomes a
    /// confirmed subscription (PendingConfirmation false) that is listed and counted as an sqs
    /// subscriber.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.a-subscription-to-a-nonexistent-queue-is-accepted-and-counted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var topic = await MakeTopic(ctx);
        var real = await MakeQueue(ctx);
        var ghost = $"arn:aws:sqs:{ctx.Region}:{ctx.Account}:{FidelityContext.UniqueName("sim2real-scn-ghostq-")}";
        var realSub = await MakeSubscription(ctx, topic, "sqs", real.Arn);
        var ghostSub = await MakeSubscription(ctx, topic, "sqs", ghost);
        Ensure(ghostSub.StartsWith($"{topic}:", StringComparison.Ordinal),
            "Subscribe to a nonexistent queue should return a confirmed SubscriptionArn under the " +
            $"topic, got {Py.Repr(ghostSub)}");
        var attrs = (await ctx.Sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = ghostSub })).Attributes;
        Ensure((attrs["Endpoint"], attrs["PendingConfirmation"]) == (ghost, "false"),
            $"the dangling subscription reports Endpoint={Py.Repr(attrs["Endpoint"])} " +
            $"PendingConfirmation={Py.Repr(attrs["PendingConfirmation"])}, expected {Py.Repr(ghost)} and 'false'");
        var listed = await Poll(() => SubscriptionsOf(ctx, [topic]), s => s.Count >= 2,
            description: "ListSubscriptions shows both subscriptions", repr: s => Py.Repr(s.Select(Row).ToList()));
        Ensure(listed.Select(s => s.SubscriptionArn).Order(StringComparer.Ordinal).SequenceEqual(new[] { realSub, ghostSub }.Order(StringComparer.Ordinal)),
            $"listing shows {Py.Repr(listed.Select(s => s.SubscriptionArn).ToList())}, expected {Py.Repr(new[] { realSub, ghostSub })}");
        Ensure(SqsCount(listed) == 2, $"the SQS count is {SqsCount(listed)}, expected 2");
    }
}
