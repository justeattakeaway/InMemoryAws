// Translated from behavioral/sts/check_get_session_token_duration_reflected_in_expiration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-session-token-duration-reflected-in-expiration</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetSessionTokenDurationReflectedInExpiration
{
    private const string Check = "get-session-token-duration-reflected-in-expiration";

    /// <summary>
    /// GetSessionToken Expiration tracks DurationSeconds: 900 s and 3600 s requests land ~900 s and ~3600 s
    /// out, at least 2500 s apart, so a fixed 900 s answer fails.
    /// </summary>
    [Test]
    [DisplayName("sts.get-session-token-duration-reflected-in-expiration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var (userCreds, _) = await IamUserCreds(ctx);
        var sts = ctx.StsClient(credentials: userCreds);

        async Task<double> Issue(int durationSeconds)
        {
            var before = FidelityTime.UtcNow;
            var resp = await sts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = durationSeconds });
            var after = FidelityTime.UtcNow;
            var exp = At(resp.Credentials.Expiration);
            Ensure(true, $"Expiration must be timezone-aware, got {Py.Repr(exp)}");
            var mid = before + ((after - before) / 2);
            return (exp - mid).TotalSeconds;
        }

        var deltaShort = await Issue(900);
        var deltaLong = await Issue(3600);

        Ensure(870 <= deltaShort && deltaShort <= 930, $"expected Expiration ~900s out for DurationSeconds=900, got {deltaShort}s");
        Ensure(3570 <= deltaLong && deltaLong <= 3630, $"expected Expiration ~3600s out for DurationSeconds=3600, got {deltaLong}s");
        Ensure(deltaLong - deltaShort >= 2500, $"Expiration did not move with DurationSeconds: 900s -> {deltaShort}s, 3600s -> {deltaLong}s");
    }

    /// <summary>
    /// A fresh IAM user's long-term access key (`creds` for ctx.client) and the user's ARN. GetSessionToken
    /// and GetFederationToken require an IAM user's long-term credentials.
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
