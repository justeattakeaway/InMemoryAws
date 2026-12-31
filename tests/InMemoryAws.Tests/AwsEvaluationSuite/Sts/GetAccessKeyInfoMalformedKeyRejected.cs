// Translated from behavioral/sts/check_get_access_key_info_malformed_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-access-key-info-malformed-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetAccessKeyInfoMalformedKeyRejected
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly string RefusedAccessKeyId = "short";

    private const string Check = "get-access-key-info-malformed-key-rejected";

    /// <summary>
    /// An AccessKeyId that doesn't match the required format must be rejected.
    /// </summary>
    [Test]
    [DisplayName("sts.get-access-key-info-malformed-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
            IamFidelity.Error(fn, result => $"expected the malformed AccessKeyId to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");

        var client = ctx.StsClient(maxAttempts: 1);

        // Positive control: GetAccessKeyInfo decodes the id structurally and does not require an
        // active credential, so a syntactically well-formed AccessKeyId must succeed. Without this,
        // the rejection below cannot be told apart from the operation refusing every call.
        var (userCreds, _) = await IamUserCreds(ctx);
        var controlKeyId = (await ctx.StsClient(credentials: userCreds).GetSessionTokenAsync(new GetSessionTokenRequest())).Credentials.AccessKeyId;
        var control = await client.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = controlKeyId });
        Ensure(!string.IsNullOrEmpty(control.Account), $"expected a well-formed AccessKeyId to resolve to an Account, got {Py.Repr(control)}");

        var (code, message) = await ClientError(() => client.GetAccessKeyInfoAsync(new GetAccessKeyInfoRequest { AccessKeyId = RefusedAccessKeyId }));
        Ensure(code == "ValidationError", $"expected ValidationError for malformed AccessKeyId, got {code}");
        Ensure(
            message == "1 validation error detected: Value 'short' at 'accessKeyId' failed to satisfy constraint: Member must have length greater than or equal to 16",
            message);
    }

    /// <summary>
    /// A fresh IAM user's long-term access key (`creds` for ctx.client) and the user's ARN. GetSessionToken
    /// and GetFederationToken take an IAM user's long-term credentials, so the check signs them with a user
    /// of its own instead of the runner's identity.
    /// </summary>
    private static async Task<(AWSCredentials, string)> IamUserCreds(FidelityContext ctx, JsonNode? policy = null)
    {
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-stsuser-");
        var user = (await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] })).User;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        if (policy is not null)
        {
            await iam.PutUserPolicyAsync(new PutUserPolicyRequest
            {
                UserName = userName,
                PolicyName = "sim2real-behav-sts",
                PolicyDocument = Dumps(policy),
            });
            ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = "sim2real-behav-sts" }));
        }

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId }));
        var creds = new BasicAWSCredentials(keyId, key.SecretAccessKey);
        // A new access key is eventually consistent: poll until STS accepts it.
        var probe = ctx.StsClient(credentials: creds);
        double? left = ctx.TimeLeftSeconds;
        var deadline = FidelityTime.Monotonic() + (left is null ? 60.0 : Math.Min(60.0, Math.Max(left!.Value - 30.0, 0.0)));

        while (true)
        {
            try
            {
                await probe.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return (creds, user.Arn);
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException($"the new IAM user's access key never authenticated: {Py.Repr(code)}", exc);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }
    }
}
