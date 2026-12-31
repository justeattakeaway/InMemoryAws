// Translated from behavioral/iam__sts/check_get_session_token_minimum_session_token_size_boundary_enforced.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamSts;

/// <summary>iam__sts.get-session-token-minimum-session-token-size-boundary-enforced</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetSessionTokenMinimumSessionTokenSizeBoundaryEnforced
{
    private const string Check = "get-session-token-minimum-session-token-size-boundary-enforced";

    /// <summary>
    /// GetSessionToken pads the session token up to a requested MinimumSessionTokenSize of 4096 bytes
    /// (SessionTokenUtilization reaching exactly 100), and refuses 4097 with the documented range error.
    /// Reference:
    /// https://docs.aws.amazon.com/sdk-for-kotlin/api/latest/sts/aws.sdk.kotlin.services.sts.model/-assume-role-request/minimum-session-token-size.html
    /// </summary>
    [Test]
    [DisplayName("iam__sts.get-session-token-minimum-session-token-size-boundary-enforced")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var userCreds = await NewAccessKey(ctx);
        // botocore's own client-side range check would otherwise raise ParamValidationError
        // locally for the over-max probe below, masking the service's own answer.
        var client = ctx.StsClient(credentials: userCreds, maxAttempts: 1);

        var unpadded = await client.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 900 });
        Ensure(
            unpadded.SessionTokenSize!.Value < 4096,
            $"a token issued without MinimumSessionTokenSize must stay below the 4096-byte maximum, got SessionTokenSize={Py.Repr(unpadded.SessionTokenSize)}");

        var padded = await client.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = 900, MinimumSessionTokenSize = 4096 });
        Ensure(
            padded.SessionTokenSize == 4096,
            $"requesting MinimumSessionTokenSize=4096 must pad the token to exactly 4096 bytes, got SessionTokenSize={Py.Repr(padded.SessionTokenSize)}");
        Ensure(
            padded.SessionTokenUtilization == 100,
            $"a token padded to the 4096-byte maximum must report SessionTokenUtilization=100, got {Py.Repr(padded.SessionTokenUtilization)}");

        // In a variable: the SDK's analyzer refuses the literal.
        var tooLarge = 4097;
        var (code, message) = await Refusal(() => client.GetSessionTokenAsync(new GetSessionTokenRequest
        {
            DurationSeconds = 900,
            MinimumSessionTokenSize = tooLarge,
        }));
        Ensure(code == "ValidationError", $"expected ValidationError for MinimumSessionTokenSize=4097, got {code}");
        Ensure(
            message == "1 validation error detected: Value '4097' at 'minimumSessionTokenSize' failed to satisfy constraint: Member must have value less than or equal to 4096",
            message);
    }

    /// <summary>
    /// A fresh IAM user's long-term access key, usable once the new key has propagated.
    /// </summary>
    private static async Task<AWSCredentials> NewAccessKey(FidelityContext ctx)
    {
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-mintoksize-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));
        var accessKey = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var keyId = accessKey.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId }));
        var creds = new BasicAWSCredentials(keyId, accessKey.SecretAccessKey);
        var probe = ctx.StsClient(credentials: creds);
        var deadline = FidelityTime.Monotonic() + 60.0;
        string? lastCode = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await probe.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return creds;
            }
            catch (AmazonServiceException exc)
            {
                lastCode = exc.ErrorCode;
                await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
            }
        }

        throw Fail($"new access key never propagated to STS; last code {Py.Repr(lastCode)}");
    }

    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be refused, but it succeeded: {Py.Repr(result)}");
}
