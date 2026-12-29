// Translated from behavioral/sns/check_subscribe_with_a_filter_policy_over_256_kib_rejected_and_creates_no_subscription.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.subscribe-with-a-filter-policy-over-256-kib-rejected-and-creates-no-subscription</summary>
[Category("AwsEvaluationSuite")]
public sealed class SubscribeWithAFilterPolicyOver256KibRejectedAndCreatesNoSubscription
{
    private const string Check = "subscribe-with-a-filter-policy-over-256-kib-rejected-and-creates-no-subscription";

    private const int MaxBytes = 262144;

    /// <summary>
    /// Subscribe with a FilterPolicy of 262145 bytes is refused with InvalidParameter and leaves the
    /// topic with no subscription; the same call at 262144 bytes subscribes the queue.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/subscription-filter-policy-constraints.html
    /// </summary>
    [Test]
    [DisplayName("sns.subscribe-with-a-filter-policy-over-256-kib-rejected-and-creates-no-subscription")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopic(ctx, "sim2real-subsize-topic-", Check);
        EnsureFullMatch($"arn:[^:]+:sns:{Regex.Escape(ctx.Region)}:{ctx.Account}:sim2real-subsize-topic-.+", topicArn,
            $"CreateTopic returned an ARN of an unexpected shape: {Py.Repr(topicArn.Split(':').Take(5))}");

        var (_, queueArn) = await QueueNamed(ctx, FidelityContext.UniqueName("sim2real-subsize-q-"), Check,
            gone: ["AWS.SimpleQueueService.NonExistentQueue"]);

        // Deleting the topic removes any subscription a wrongly accepted call would have made.
        var (accepted, error) = await FidelityContext.Capture(() => sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topicArn, Protocol = "sqs", Endpoint = queueArn, ReturnSubscriptionArn = true,
            Attributes = new() { ["FilterPolicy"] = SizedPolicy(MaxBytes + 1) },
        }));
        if (error is null)
        {
            throw Fail($"a {MaxBytes + 1}-byte FilterPolicy was accepted: {Py.Repr(accepted!.SubscriptionArn)}");
        }

        var got = (error.Code, error.Message);
        var want = ("InvalidParameter",
            $"Invalid parameter: Attributes Reason: FilterPolicy: must be at most {MaxBytes} bytes long in UTF-8 encoding");
        Ensure(got == want, $"a {MaxBytes + 1}-byte FilterPolicy: expected {Py.Repr(want)}, got {Py.Repr(got)}");

        var afterRefusal = await ByTopic(ctx, topicArn);
        Ensure(afterRefusal.Count == 0, $"the refused Subscribe left subscriptions on the topic: {afterRefusal.Count}");

        var atMax = SizedPolicy(MaxBytes);
        var sub = await Subscribe(ctx, topicArn, queueArn, new() { ["FilterPolicy"] = atMax });
        EnsureFullMatch($"{Regex.Escape(topicArn)}:[0-9a-f-]{{36}}", sub,
            $"an SQS subscription ARN must be the topic ARN plus a UUID, got shape {Py.Repr(sub.Split(':').Take(5))}");

        const double budget = 60.0;
        var start = FidelityTime.StartNew();
        while (true)
        {
            var listed = (await ByTopic(ctx, topicArn)).Select(s => (s.SubscriptionArn, s.Endpoint)).ToHashSet();
            if (listed.SetEquals([(sub, queueArn)]))
            {
                break;
            }

            if (start.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"after {budget:F0}s the topic listed {listed.Count} subscription(s), not only the new one");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var stored = (await SubscriptionAttributes(ctx, sub)).GetValueOrDefault("FilterPolicy");
        Ensure(stored is not null && JsonNode.DeepEquals(JsonNode.Parse(stored), JsonNode.Parse(atMax)),
            $"the {MaxBytes}-byte FilterPolicy was not stored as sent; stored {(stored ?? "").Length} characters");
    }

    /// <summary>A filter policy on one key whose compact JSON text is <paramref name="total"/> bytes long.</summary>
    private static string SizedPolicy(int total)
    {
        const string empty = """{"region":[""]}""";
        var text = $"{{\"region\":[\"{new string('r', total - empty.Length)}\"]}}";
        Ensure(Encoding.UTF8.GetByteCount(text) == total, $"policy text is {Encoding.UTF8.GetByteCount(text)} bytes, wanted {total}");
        return text;
    }
}
