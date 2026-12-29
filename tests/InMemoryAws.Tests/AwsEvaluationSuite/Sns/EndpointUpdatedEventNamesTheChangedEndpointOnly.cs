// Translated from behavioral/sns/check_endpoint_updated_event_names_the_changed_endpoint_only.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsPlatformEndpointChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.endpoint-updated-event-names-the-changed-endpoint-only</summary>
[Category("AwsEvaluationSuite")]
public sealed class EndpointUpdatedEventNamesTheChangedEndpointOnly
{
    private const string Label = "sns-endpoint-updated-event";

    private static readonly string[] Labels = ["changed", "untouched"];

    /// <summary>
    /// Changing one platform endpoint's CustomUserData publishes an EndpointUpdated event naming
    /// that endpoint to the EventEndpointUpdated topic, and the new value reads back.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/application-event-notifications.html
    /// </summary>
    [Test]
    [DisplayName("sns.endpoint-updated-event-names-the-changed-endpoint-only")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-behav-epupd-t-"), Label);
        var url = await SubscribedQueue(ctx, topicArn, "sim2real-behav-epupd-q-", Label);

        var appArn = await BaiduApplication(ctx, "sim2real-behav-epupd-app-", new() { ["EventEndpointUpdated"] = topicArn });

        var endpoints = new List<string>();
        foreach (var label in Labels)
        {
            var channel = BaiduChannel(FidelityContext.UniqueName($"sim2real-{label}-"));
            endpoints.Add(await BaiduEndpoint(ctx, appArn, channel, FidelityContext.UniqueName("user-"), "before"));
        }

        var (changed, untouched) = (endpoints[0], endpoints[1]);

        await sns.SetEndpointAttributesAsync(new SetEndpointAttributesRequest { EndpointArn = changed, Attributes = new() { ["CustomUserData"] = "after" } });

        var envelopes = await EventEnvelopes(ctx, url, changed, "an EndpointUpdated event");
        var events = envelopes.Select(EventOf).ToList();
        var shapes = events.Where(e => Get(e, "EndpointArn") == changed)
            .Select(e => Pick(e, "EventType", "Type", "Resource", "Service")).ToList();
        var want = new Dictionary<string, object?>
        {
            ["EventType"] = "EndpointUpdated", ["Type"] = "EndpointUpdated", ["Resource"] = appArn, ["Service"] = "SNS",
        };
        Ensure(shapes.Count > 0 && shapes.All(s => Py.Equal(s, want)),
            $"the events naming the changed endpoint carried {Py.Repr(shapes)}, expected {Py.Repr(want)}");
        Ensure(envelopes.All(e => Get(e, "TopicArn") == topicArn),
            $"events arrived through {Py.Repr(envelopes.Select(e => Get(e, "TopicArn")).Distinct())}, " +
            "expected only the configured EventEndpointUpdated topic");
        var strays = events.Where(e => Get(e, "EndpointArn") != changed).ToList();
        Ensure(strays.Count == 0, $"events named an endpoint that was never updated: {ReprAll(strays)}");

        var now = await ReadUntilOk(ctx, () => EndpointAttributes(ctx, changed),
            a => a.GetValueOrDefault("CustomUserData") == "after", "the update reads back");
        Ensure(now.GetValueOrDefault("CustomUserData") == "after",
            $"the updated endpoint reads CustomUserData {Py.Repr(now.GetValueOrDefault("CustomUserData"))}, expected 'after'");
        var other = await ReadUntilOk(ctx, () => EndpointAttributes(ctx, untouched),
            a => a.GetValueOrDefault("CustomUserData") == "before", "the untouched value reads");
        Ensure(other.GetValueOrDefault("CustomUserData") == "before",
            $"the untouched endpoint reads CustomUserData {Py.Repr(other.GetValueOrDefault("CustomUserData"))}, expected 'before'");
    }
}
