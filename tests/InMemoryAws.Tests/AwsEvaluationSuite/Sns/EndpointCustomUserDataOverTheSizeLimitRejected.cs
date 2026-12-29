// Translated from behavioral/sns/check_endpoint_custom_user_data_over_the_size_limit_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsPlatformEndpointChecks;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.endpoint-custom-user-data-over-the-size-limit-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class EndpointCustomUserDataOverTheSizeLimitRejected
{
    /// <summary>
    /// SetEndpointAttributes accepts a CustomUserData of exactly 2048 UTF-8 bytes and refuses 2049
    /// bytes as InvalidParameter, counting bytes rather than characters, and keeps the prior value.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_SetEndpointAttributes.html
    /// </summary>
    [Test]
    [DisplayName("sns.endpoint-custom-user-data-over-the-size-limit-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var appArn = await BaiduApplication(ctx, "sim2real-behav-epcud-app-");
        var channel = BaiduChannel(FidelityContext.UniqueName("sim2real-epcud-"));
        var endpoint = await BaiduEndpoint(ctx, appArn, channel, FidelityContext.UniqueName("user-"));

        Task<SetEndpointAttributesResponse> SetCustomUserData(string value) => sns.SetEndpointAttributesAsync(new SetEndpointAttributesRequest
        {
            EndpointArn = endpoint, Attributes = new() { ["CustomUserData"] = value },
        });

        async Task<string?> CustomData() => (await EndpointAttributes(ctx, endpoint)).GetValueOrDefault("CustomUserData");

        var atLimit = new string('\u00e9', 1024); // 1024 characters, 2048 bytes in UTF-8
        await SetCustomUserData(atLimit);
        var read = await ReadUntilOk(ctx, CustomData, v => v == atLimit, "the 2048-byte value reads back");
        Ensure(read == atLimit,
            $"a 2048-byte CustomUserData read back as {(read ?? "").Length} characters, expected the 1024 characters that were set");

        var over = new string('\u20ac', 683); // 683 characters, 2049 bytes in UTF-8
        var got = await Refusal(() => SetCustomUserData(over));
        Ensure(got == ("InvalidParameter",
                "Invalid parameter: Attributes Reason: Invalid value for attribute: CustomUserData: " +
                "must be at most 2048 bytes long in UTF-8 encoding"),
            $"a 2049-byte CustomUserData of 683 characters gave {Py.Repr(got)}");

        var kept = await ReadUntilOk(ctx, CustomData, v => v == atLimit, "the prior value still reads after the refusal");
        Ensure(kept == atLimit,
            $"after the refused update CustomUserData reads {(kept ?? "").Length} characters, expected the 1024 characters set before it");
    }
}
