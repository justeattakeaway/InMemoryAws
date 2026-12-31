// Translated from behavioral/sts/check_get_session_token_expiration_timestamp_precision_preserved.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-session-token-expiration-timestamp-precision-preserved</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetSessionTokenExpirationTimestampPrecisionPreserved
{
    private const string Check = "get-session-token-expiration-timestamp-precision-preserved";

    /// <summary>
    /// GetSessionToken's Credentials.Expiration is a UTC whole-second timestamp (no sub-second part, no
    /// float drift) that lands at issuance time + DurationSeconds.
    /// </summary>
    [Test]
    [DisplayName("sts.get-session-token-expiration-timestamp-precision-preserved")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var (userCreds, _) = await IamUserCreds(ctx);
        var sts = ctx.StsClient(credentials: userCreds);

        // minimum allowed value
        var durationSeconds = 900;
        var before = FidelityTime.UtcNow;
        var creds = (await sts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = durationSeconds })).Credentials;
        var after = FidelityTime.UtcNow;
        var expiration = At(creds.Expiration);

        Ensure(true, $"expected Expiration to be timezone-aware, got naive datetime {Py.Repr(expiration)}");
        Ensure(
            expiration.Offset.TotalSeconds == 0,
            $"expected Expiration offset 0 (UTC), got offset {Py.Str(expiration.Offset)} on {Py.Repr(expiration)}");

        // STS truncates Expiration to the whole second on the wire.
        Ensure(
            expiration.Microsecond == 0,
            $"expected Expiration microsecond=0 (whole-second precision), got microsecond={expiration.Microsecond} on {Py.Repr(expiration)}");

        // Catches float drift in a round trip even when microsecond reads as 0.
        var epoch = (expiration.ToUnixTimeMilliseconds() / 1000.0);
        Ensure(epoch == (int)(epoch), $"expected Expiration epoch to be an exact whole second with no float drift, got epoch={epoch}");

        // Window of +/-5s absorbs request/response latency.
        var lowerBound = before + TimeSpan.FromSeconds(durationSeconds - 5);
        var upperBound = after + TimeSpan.FromSeconds(durationSeconds + 5);
        Ensure(
            lowerBound <= expiration && expiration <= upperBound,
            $"expected Expiration in [{Py.Repr(lowerBound)}, {Py.Repr(upperBound)}] for DurationSeconds={durationSeconds}, got {Py.Repr(expiration)}");
    }

    /// <summary>
    /// A fresh IAM user's long-term access key (`creds` for ctx.client) and the user's ARN. GetSessionToken
    /// requires an IAM user's long-term credentials.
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
