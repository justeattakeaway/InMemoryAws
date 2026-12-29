// Translated from behavioral/sns/check_endpoint_deleted_event_reaches_the_application_event_topic.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsPlatformEndpointChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.endpoint-deleted-event-reaches-the-application-event-topic</summary>
[Category("AwsEvaluationSuite")]
public sealed class EndpointDeletedEventReachesTheApplicationEventTopic
{
    private const string Label = "sns-endpoint-deleted-event";

    private static readonly string[] Labels = ["doomed", "kept"];

    /// <summary>
    /// Deleting a platform endpoint publishes an EndpointDeleted event naming that endpoint
    /// to the application's EventEndpointDeleted topic, while its sibling endpoint stays readable.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/application-event-notifications.html
    /// </summary>
    [Test]
    [DisplayName("sns.endpoint-deleted-event-reaches-the-application-event-topic")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-behav-epdel-t-"), Label);
        var url = await SubscribedQueue(ctx, topicArn, "sim2real-behav-epdel-q-", Label);

        var appArn = await BaiduApplication(ctx, "sim2real-behav-epdel-app-");
        await sns.SetPlatformApplicationAttributesAsync(new SetPlatformApplicationAttributesRequest
        {
            PlatformApplicationArn = appArn, Attributes = new() { ["EventEndpointDeleted"] = topicArn },
        });

        // The attribute set on an existing application becomes readable only after a delay.
        var configured = await ReadUntilOk(ctx,
            async () => (await sns.GetPlatformApplicationAttributesAsync(new GetPlatformApplicationAttributesRequest { PlatformApplicationArn = appArn })).Attributes ?? [],
            attrs => attrs.GetValueOrDefault("EventEndpointDeleted") == topicArn, "EventEndpointDeleted reads back as the configured topic");
        Ensure(configured.GetValueOrDefault("EventEndpointDeleted") == topicArn,
            $"EventEndpointDeleted read back as {Py.Repr(configured.GetValueOrDefault("EventEndpointDeleted"))}, expected the topic it was set to");

        var endpoints = new List<string>();
        foreach (var label in Labels)
        {
            var channel = BaiduChannel(FidelityContext.UniqueName($"sim2real-{label}-"));
            endpoints.Add(await BaiduEndpoint(ctx, appArn, channel, FidelityContext.UniqueName("user-")));
        }

        var (doomed, kept) = (endpoints[0], endpoints[1]);

        await sns.DeleteEndpointAsync(new DeleteEndpointRequest { EndpointArn = doomed });

        var envelopes = await EventEnvelopes(ctx, url, doomed, "an EndpointDeleted event");
        var events = envelopes.Select(EventOf).ToList();
        var mine = events.Where(e => Get(e, "EndpointArn") == doomed).ToList();
        var types = mine.Select(e => Get(e, "EventType")).ToList();
        Ensure(types.Count > 0 && types.All(t => t == "EndpointDeleted"),
            $"the event naming the deleted endpoint carried EventType {Py.Repr(types)}, expected only 'EndpointDeleted'");
        Ensure(envelopes.All(e => Get(e, "TopicArn") == topicArn),
            $"events arrived through {Py.Repr(envelopes.Select(e => Get(e, "TopicArn")).Distinct())}, expected only the configured event topic");
        Ensure(envelopes.All(e => Get(e, "Type") == "Notification"),
            $"event envelopes carried Type {Py.Repr(envelopes.Select(e => Get(e, "Type")))}");
        Ensure(events.All(e => Get(e, "EndpointArn") != kept), $"an event named the endpoint that was never deleted: {ReprAll(events)}");
        var shape = Pick(mine[0], "Type", "Resource", "Service");
        Ensure(Py.Equal(shape, new Dictionary<string, object?> { ["Type"] = "EndpointDeleted", ["Resource"] = appArn, ["Service"] = "SNS" }),
            $"the EndpointDeleted event carried {Py.Repr(shape)}, expected Type 'EndpointDeleted', the " +
            "application ARN as Resource and Service 'SNS'");

        var gone = await EndpointGone(ctx, doomed);
        Ensure(gone == ("NotFound", "Endpoint does not exist"), $"reading the deleted endpoint gave {Py.Repr(gone)}");
        var still = await EndpointAttributes(ctx, kept);
        Ensure(still.GetValueOrDefault("Enabled") == "true",
            $"the sibling endpoint read back Enabled={Py.Repr(still.GetValueOrDefault("Enabled"))}, expected 'true'");
    }
}
