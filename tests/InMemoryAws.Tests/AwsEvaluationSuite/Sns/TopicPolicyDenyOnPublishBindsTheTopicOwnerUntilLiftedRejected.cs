// Translated from behavioral/sns/check_topic_policy_deny_on_publish_binds_the_topic_owner_until_lifted_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-policy-deny-on-publish-binds-the-topic-owner-until-lifted-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicPolicyDenyOnPublishBindsTheTopicOwnerUntilLiftedRejected
{
    private const string Check = "topic-policy-deny-on-publish-binds-the-topic-owner-until-lifted-rejected";

    /// <summary>
    /// A topic policy that explicitly denies sns:Publish to the owner's account refuses the owner's
    /// own Publish with AuthorizationError and delivers nothing; lifting the Deny restores delivery.
    /// </summary>
    [Test]
    [DisplayName("sns.topic-policy-deny-on-publish-binds-the-topic-owner-until-lifted-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var (url, queueArn) = await CreateQueue(ctx, "sim2real-sns-ownerdeny-q-", Check);

        var topic = FidelityContext.UniqueName("sim2real-sns-ownerdeny-t-");
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = topic, Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));

        await AllowTopic(ctx, url, queueArn, topicArn);
        await Subscribe(ctx, topicArn, queueArn, new() { ["RawMessageDelivery"] = "true" });

        var defaultPolicy = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topicArn })).Attributes["Policy"];

        var before = FidelityContext.UniqueName("before-deny-");
        await sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = before });
        var latency = await Await(ctx, url, before);

        var deny = JsonNode.Parse(defaultPolicy)!.AsObject();
        deny["Statement"]!.AsArray().Add(new JsonObject
        {
            ["Sid"] = "OwnerMayNotPublish",
            ["Effect"] = "Deny",
            ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
            ["Action"] = "SNS:Publish",
            ["Resource"] = topicArn,
        });
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topicArn, AttributeName = "Policy", AttributeValue = deny.ToJsonString(),
        });

        var blocked = FidelityContext.UniqueName("while-denied-");
        (string? Code, string? Message)? got = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = blocked }));
            if (error is not null)
            {
                got = (error.Code, error.Message ?? "");
                break;
            }

            // A new topic policy applies after a short propagation delay; only a publish accepted
            // before the Deny took effect waits here, and its delivery is drained below.
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 2)));
        }

        Ensure(got is not null, "the owner's Publish was never refused after the Deny was set");
        AssertExplicitDeny(got.Value, "the denied owner Publish");
        await Drain(ctx, url);

        var refused = FidelityContext.UniqueName("refused-");
        var again = await Refusal(() => sns.PublishAsync(new PublishRequest { TopicArn = topicArn, Message = refused }));
        AssertExplicitDeny(again, "a second Publish under the Deny");
        var seen = await Collect(ctx, url, latency);
        Ensure(!seen.Contains(refused), $"a refused Publish reached the queue: {Py.Repr(seen)}");

        var still = JsonNode.Parse((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topicArn })).Attributes["Policy"])!;
        var sids = still["Statement"]!.AsArray().Select(s => (string?)s?["Sid"]).ToList();
        Ensure(sids.Contains("OwnerMayNotPublish"), $"the Deny statement must read back, got Sids {Py.Repr(sids)}");

        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topicArn, AttributeName = "Policy", AttributeValue = defaultPolicy,
        });
        var after = FidelityContext.UniqueName("after-lift-");
        await PublishWithRetry(sns, topicArn, after);
        // A publish accepted while the Deny was still applying may land late; only it is tolerated.
        await Await(ctx, url, after, tolerate: "while-denied-");
    }

    /// <summary>Raw bodies one short receive yields; each is deleted once read.</summary>
    private static async Task<List<string>> Drain(FidelityContext ctx, string url) =>
        (await ReceiveAndDelete(ctx, url, waitSeconds: 1)).Select(m => m.Body).ToList();

    /// <summary>Seconds until <paramref name="want"/> arrives; any other body (but one starting <paramref name="tolerate"/>) fails.</summary>
    private static async Task<double> Await(FidelityContext ctx, string url, string want, string tolerate = "", double budgetS = 90.0)
    {
        var start = FidelityTime.StartNew();
        while (true)
        {
            var bodies = await Drain(ctx, url);
            var stray = bodies.Where(b => b != want && !(tolerate.Length > 0 && b.StartsWith(tolerate, StringComparison.Ordinal))).ToList();
            Ensure(stray.Count == 0, $"waiting for {Py.Repr(want)}, the queue delivered {Py.Repr(stray)}");
            if (bodies.Contains(want))
            {
                return start.Elapsed.TotalSeconds;
            }

            if (start.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"{Py.Repr(want)} did not arrive within {budgetS}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Every body received over max(10 s, 3L).</summary>
    private static async Task<List<string>> Collect(FidelityContext ctx, string url, double latencyS)
    {
        var deadline = FidelityTime.StartNew();
        var window = TimeSpan.FromSeconds(Math.Max(10.0, 3 * latencyS));
        var seen = new List<string>();
        while (true)
        {
            seen.AddRange(await Drain(ctx, url));
            if (deadline.Elapsed >= window)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Publish <paramref name="body"/>, waiting out a lifted Deny that has not taken effect yet (bounded).</summary>
    private static async Task PublishWithRetry(AmazonSimpleNotificationServiceClient sns, string arn, string body)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => sns.PublishAsync(new PublishRequest { TopicArn = arn, Message = body }));
            if (error is null)
            {
                return;
            }

            if (error.Code != "AuthorizationError" || attempt == 9)
            {
                throw error.Exception;
            }

            // A replaced topic policy applies after a short propagation delay; only a publish still
            // refused by the lifted Deny waits here.
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 2)));
        }
    }

    /// <summary>
    /// <paramref name="got"/> is AuthorizationError for SNS:Publish under a resource-policy explicit deny.
    /// The caller and topic ARNs the message embeds are run-specific; only its fixed parts are graded.
    /// </summary>
    private static void AssertExplicitDeny((string? Code, string? Message) got, string what)
    {
        var (code, message) = got;
        message ??= "";
        Ensure(code == "AuthorizationError", $"{what} must be AuthorizationError, got {Py.Repr(code)}");
        const string head = "User: arn:aws:";
        const string tail = " with an explicit deny in a resource-based policy";
        Ensure(message.StartsWith(head, StringComparison.Ordinal) && message.EndsWith(tail, StringComparison.Ordinal),
            $"{what}: the message must start {Py.Repr(head)} and end {Py.Repr(tail)}, got {Py.Repr(message)}");
        const string action = " is not authorized to perform: SNS:Publish on resource: arn:aws:sns:";
        var count = (message.Length - message.Replace(action, "", StringComparison.Ordinal).Length) / action.Length;
        Ensure(count == 1, $"{what}: the message must name the denied action once as {Py.Repr(action)}, got {Py.Repr(message)}");
    }
}
