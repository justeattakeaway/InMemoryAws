// Translated from behavioral/sns/check_create_platform_endpoint_same_token_with_other_custom_user_data_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsPlatformEndpointChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.create-platform-endpoint-same-token-with-other-custom-user-data-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreatePlatformEndpointSameTokenWithOtherCustomUserDataRejected
{
    /// <summary>
    /// CreatePlatformEndpoint is idempotent for a token with identical attributes, and refuses the
    /// same token with other CustomUserData as InvalidParameter, leaving the endpoint unchanged.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_CreatePlatformEndpoint.html
    /// </summary>
    [Test]
    [DisplayName("sns.create-platform-endpoint-same-token-with-other-custom-user-data-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var appArn = await BaiduApplication(ctx, "sim2real-behav-eptok-app-");
        var channel = BaiduChannel(FidelityContext.UniqueName("sim2real-eptok-"));
        var userId = FidelityContext.UniqueName("user-");
        var first = await BaiduEndpoint(ctx, appArn, channel, userId, "original");

        var again = await BaiduEndpoint(ctx, appArn, channel, userId, "original");
        Ensure(again == first,
            $"repeating the create with identical input returned a different endpoint ARN; same={Py.Repr(again == first)}");

        var got = await Refusal(() => sns.CreatePlatformEndpointAsync(EndpointRequest(appArn, channel, userId, "replacement")));
        Ensure(got == ("InvalidParameter",
                $"Invalid parameter: Token Reason: Endpoint {first} already exists with the same Token, but different attributes."),
            $"re-creating the token with other CustomUserData gave {Py.Repr(got)}");

        var now = await ReadUntilOk(ctx, () => EndpointAttributes(ctx, first),
            a => a.GetValueOrDefault("CustomUserData") == "original", "the original value reads");
        Ensure(now.GetValueOrDefault("CustomUserData") == "original",
            "after the refused create the endpoint reads CustomUserData " +
            $"{Py.Repr(now.GetValueOrDefault("CustomUserData"))}, expected 'original'");
        var listed = await ReadUntilOk(ctx, () => Listed(ctx, appArn), arns => arns.Contains(first),
            "the endpoint appears in ListEndpointsByPlatformApplication");
        Ensure(listed.SequenceEqual([first]), $"the application lists {listed.Count} endpoint(s), expected exactly the one created");
    }

    /// <summary>Every endpoint ARN the application lists, across pages.</summary>
    private static async Task<List<string>> Listed(FidelityContext ctx, string appArn)
    {
        var arns = new List<string>();
        await foreach (var page in ctx.Sns.Paginators.ListEndpointsByPlatformApplication(
                           new ListEndpointsByPlatformApplicationRequest { PlatformApplicationArn = appArn }).Responses)
        {
            arns.AddRange((page.Endpoints ?? []).Select(e => e.EndpointArn));
        }

        return arns;
    }
}
