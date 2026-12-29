// Translated from behavioral/sns/check_delete_endpoint_malformed_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsPlatformEndpointChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.delete-endpoint-malformed-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteEndpointMalformedArnRejected
{
    /// <summary>
    /// DeleteEndpoint refuses an EndpointArn that is not an endpoint ARN with InvalidParameter and
    /// deletes nothing, while the endpoint's own ARN deletes it.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_DeleteEndpoint.html
    /// </summary>
    [Test]
    [DisplayName("sns.delete-endpoint-malformed-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var appArn = await BaiduApplication(ctx, "sim2real-behav-epdelarn-app-");
        var channel = BaiduChannel(FidelityContext.UniqueName("sim2real-epdelarn-"));
        var endpoint = await BaiduEndpoint(ctx, appArn, channel, FidelityContext.UniqueName("user-"));

        var got = await Refusal(() => sns.DeleteEndpointAsync(new DeleteEndpointRequest { EndpointArn = "not-an-endpoint-arn" }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: EndpointArn Reason: An ARN must have at least 6 elements, not 1"),
            $"DeleteEndpoint of a string that is not an ARN gave {Py.Repr(got)}");
        var got2 = await Refusal(() => sns.DeleteEndpointAsync(new DeleteEndpointRequest { EndpointArn = appArn }));
        Ensure(got2 == ("InvalidParameter", "Invalid parameter: EndpointArn Reason: Wrong number of slashes in relative portion of the ARN."),
            $"DeleteEndpoint naming the platform application's ARN gave {Py.Repr(got2)}");

        var appAttrs = (await sns.GetPlatformApplicationAttributesAsync(new GetPlatformApplicationAttributesRequest { PlatformApplicationArn = appArn })).Attributes ?? [];
        Ensure(appAttrs.GetValueOrDefault("Enabled") == "true",
            $"after the refused deletes the application reads Enabled {Py.Repr(appAttrs.GetValueOrDefault("Enabled"))}");
        var alive = await EndpointAttributes(ctx, endpoint);
        Ensure(alive.GetValueOrDefault("Token") == channel,
            $"after the refused deletes the endpoint reads Token {Py.Repr(alive.GetValueOrDefault("Token"))}, expected " +
            "the token it was created with");

        await sns.DeleteEndpointAsync(new DeleteEndpointRequest { EndpointArn = endpoint });
        var gone = await EndpointGone(ctx, endpoint);
        Ensure(gone == ("NotFound", "Endpoint does not exist"),
            $"reading the endpoint after its own ARN deleted it gave {Py.Repr(gone)}");
    }
}
