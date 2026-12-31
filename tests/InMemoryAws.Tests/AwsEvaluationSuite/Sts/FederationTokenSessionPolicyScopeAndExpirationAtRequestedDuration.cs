// Translated from behavioral/sts/check_federation_token_session_policy_scope_and_expiration_at_requested_duration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.federation-token-session-policy-scope-and-expiration-at-requested-duration</summary>
[Category("AwsEvaluationSuite")]
public sealed class FederationTokenSessionPolicyScopeAndExpirationAtRequestedDuration
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedDurationSeconds = MinDurationS - 1;

    private const string Check = "federation-token-session-policy-scope-and-expiration-at-requested-duration";

    // : GetFederationToken DurationSeconds floor.
    private const int MinDurationS = 900;
    // : Client/server skew and request latency on a clock-based bound.
    private const int ToleranceS = 120;

    /// <summary>
    /// GetFederationToken at the 900 s floor reports Expiration = issuance (the response's Date) + 900 s
    /// within 120 s on both bounds; its credentials perform only what the session policy allows, and a
    /// duration below the floor is refused with ValidationError. Reference:
    /// https://docs.aws.amazon.com/STS/latest/APIReference/API_GetFederationToken.html
    /// </summary>
    [Test]
    [DisplayName("sts.federation-token-session-policy-scope-and-expiration-at-requested-duration")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a federated session creates a bucket its session policy does not allow")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The user's own policy grants CreateBucket, so only the session policy withholds it.
        var userCreds = await IamUserCreds(
            ctx,
            new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("sts:GetFederationToken", "s3:ListAllMyBuckets", "s3:CreateBucket"),
                    ["Resource"] = "*",
                }),
            });
        var sts = ctx.StsClient(credentials: userCreds);
        var clock = new ServerClock(sts);
        var bucketName = FidelityContext.UniqueName("sim2real-behav-fed-");
        ctx.OnCleanup(() => DeleteBucketIfExists(ctx.S3, bucketName));

        JsonNode? policyDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
        };
        var fedName = Py.Head(FidelityContext.UniqueName("sim2real-fed-"), 32);

        // A new access key and its user policy propagate over seconds: poll the call itself.
        var deadline = FidelityTime.Monotonic() + 120.0;

        GetFederationTokenResponse resp = default!;
        while (true)
        {
            try
            {
                resp = await sts.GetFederationTokenAsync(new GetFederationTokenRequest
                {
                    Name = fedName,
                    Policy = Dumps(policyDoc),
                    DurationSeconds = MinDurationS,
                });
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw new FidelityAssertionException($"the new IAM user's GetFederationToken never succeeded: {Py.Repr(exc.ErrorCode)}", exc);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }

        Ensure(!string.IsNullOrEmpty(clock.Header), "the GetFederationToken response carried no Date header");
        var issuedAt = clock.Now;
        var creds = resp.Credentials;
        var lifetimeS = (At(creds.Expiration) - issuedAt).TotalSeconds;
        Ensure(
            Math.Abs(lifetimeS - MinDurationS) <= ToleranceS,
            $"DurationSeconds={MinDurationS} must yield an Expiration {MinDurationS}s after issuance (within {ToleranceS}s); got {lifetimeS:F0}s (issued {issuedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture)}, expires {At(creds.Expiration).ToString("O", System.Globalization.CultureInfo.InvariantCulture)})");
        var fedUserArn = resp.FederatedUser.Arn;
        Ensure(
            fedUserArn.EndsWith($"federated-user/{fedName}", StringComparison.Ordinal),
            $"FederatedUser.Arn must end in federated-user/{fedName}; got {Py.Repr(fedUserArn)}");

        var fedS3 = ctx.S3Client(credentials: creds);

        // Allowed action: the session policy grants s3:ListAllMyBuckets, so an AccessDenied here
        // fails the check.
        await fedS3.ListBucketsAsync(new ListBucketsRequest());

        // Disallowed action (not in the scoping policy) is denied.
        var createKwargs = new PutBucketRequest { BucketName = bucketName };

        if (ctx.Region != "us-east-1")
        {
            // us-east-1 is CreateBucket's default region: S3 rejects it as an explicit
            // LocationConstraint.
            createKwargs.BucketRegionName = ctx.Region;
        }

        var (code, message) = await ClientError(() => fedS3.PutBucketAsync(createKwargs));
        Ensure(
            code == "AccessDenied",
            $"s3:CreateBucket is absent from the session policy, so it must be refused with exactly AccessDenied; got {Py.Repr(code)}");
        Ensure(
            message == $"User: {fedUserArn} is not authorized to perform: s3:CreateBucket on resource: \"arn:aws:s3:::{bucketName}\" because no session policy allows the s3:CreateBucket action",
            message);

        // Effect absent: the bucket the denied call tried to create does not exist.
        var adminNames = ((await ctx.S3.ListBucketsAsync(new ListBucketsRequest())).Buckets ?? []).Select(b => b.BucketName).ToList();
        Ensure(
            !adminNames.Contains(bucketName),
            $"the denied CreateBucket must have had no effect, but {Py.Repr(bucketName)} is in the account's bucket list");

        // botocore validates min=900 locally; client-side validation is off so 899 reaches STS.
        var stsUnvalidated = ctx.StsClient(credentials: userCreds);
        var floor = await ClientError(() => stsUnvalidated.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = Py.Head(FidelityContext.UniqueName("sim2real-fed-short-"), 32),
            Policy = Dumps(policyDoc),
            DurationSeconds = RefusedDurationSeconds,
        }));
        var expected = ("ValidationError", "1 validation error detected: Value '899' at 'durationSeconds' failed to satisfy constraint: Member must have value greater than or equal to 900");
        Ensure(floor == expected, $"DurationSeconds=899: expected {Py.Repr(expected)}, got {Py.Repr(floor)}");
    }

    /// <summary>
    /// The (code, message) of the ClientError `fn` raises; an unexpected success fails loudly.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError(Func<Task> fn) =>
        IamFidelity.Error(fn, "the call succeeded where AWS refuses it");

    private static async Task DeleteBucketIfExists(AmazonS3Client s3, string bucketName)
    {
        try
        {
            await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucketName });
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode != "NoSuchBucket")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// A fresh IAM user's long-term access key (`creds` for ctx.client); GetFederationToken requires an IAM
    /// user's long-term credentials.
    /// </summary>
    private static async Task<AWSCredentials> IamUserCreds(FidelityContext ctx, JsonNode? policy)
    {
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-stsuser-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }), "NoSuchEntity"));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = userName,
            PolicyName = "sim2real-behav-sts",
            PolicyDocument = Dumps(policy),
        });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = "sim2real-behav-sts" }),
            "NoSuchEntity"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId }),
            "NoSuchEntity"));
        return new BasicAWSCredentials(keyId, key.SecretAccessKey);
    }
}
