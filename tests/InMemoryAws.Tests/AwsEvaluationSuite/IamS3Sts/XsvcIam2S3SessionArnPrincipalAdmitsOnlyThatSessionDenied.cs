// Translated from behavioral/iam__s3__sts/check_xsvc_iam_2_s3_session_arn_principal_admits_only_that_session_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3Sts;

/// <summary>iam__s3__sts.xsvc-iam-2-s3-session-arn-principal-admits-only-that-session-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class XsvcIam2S3SessionArnPrincipalAdmitsOnlyThatSessionDenied
{
    private const string Check = "xsvc-iam-2-s3-session-arn-principal-admits-only-that-session-denied";

    // Tags that attribute any resource left behind to this check.
    private static readonly List<IamTag> ResTags =
    [
        new IamTag { Key = "sim2real", Value = "true" },
        new IamTag { Key = "sim2real:check", Value = Check },
    ];

    /// <summary>
    /// A bucket policy naming an assumed-role session ARN admits only that session name: two separately
    /// minted 'alpha' sessions read the object's exact bytes, while a 'beta' session of the same role is
    /// refused with exactly AccessDenied.
    /// </summary>
    [Test]
    [DisplayName("iam__s3__sts.xsvc-iam-2-s3-session-arn-principal-admits-only-that-session-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var s3 = ctx.S3;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var baseValue = FidelityContext.UniqueName("sim2real-xsvc-s3sts-sa-");
        var roleName = baseValue;
        var userName = $"{baseValue}-u";
        var bucket = baseValue.ToLowerInvariant();
        var obj = "pinned/probe.bin";
        var body = Enumerable.Repeat(Guid.NewGuid().ToByteArray(), 8).SelectMany(x => x).ToArray();

        await Bucket(ctx, s3, bucket);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = obj, InputStream = new MemoryStream(body) });
        var roleArn = await BareRole(ctx, iam, account, roleName);
        var (userArn, userCreds) = await MintAssumer(ctx, iam, account, userName, roleName);
        var stsAsUser = ctx.StsClient(credentials: userCreds);

        var alpha = await Assume(stsAsUser, roleArn, "alpha");
        var beta = await Assume(stsAsUser, roleArn, "beta");
        var pinned = $"arn:aws:sts::{account}:assumed-role/{roleName}/alpha";
        Ensure(alpha.AssumedRoleUser.Arn == pinned, $"alpha session ARN {Py.Repr(alpha.AssumedRoleUser)}");
        Ensure(
            beta.AssumedRoleUser.Arn == $"arn:aws:sts::{account}:assumed-role/{roleName}/beta",
            $"beta session ARN {Py.Repr(beta.AssumedRoleUser)}");

        var bucketPolicy = Policy(new JsonObject
        {
            ["Sid"] = "SessionArnPrincipal",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = pinned },
            ["Action"] = "s3:GetObject",
            ["Resource"] = $"arn:aws:s3:::{bucket}/*",
        });
        await Settle(
            () => Outcome(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = bucketPolicy })),
            "OK",
            description: "PutBucketPolicy naming the alpha session ARN",
            streak: 1);
        JsonNode? stored = JsonNode.Parse((await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy)!["Statement"];
        Ensure(
            Py.Equal(stored!.AsArray().Select(s => s!["Principal"]).ToList(), new List<JsonNode?> { new JsonObject { ["AWS"] = pinned } }),
            $"S3 must store the session ARN principal verbatim; got {Py.Repr(stored)}");

        AmazonS3Client SessionS3(AssumeRoleResponse resp)
        {
            var c = resp.Credentials;
            return ctx.S3Client(credentials: Creds(c.AccessKeyId, c.SecretAccessKey, c.SessionToken));
        }

        var asAlpha = SessionS3(alpha);
        var asBeta = SessionS3(beta);

        // Positive control first: the pinned session reads.
        await Settle(async () => (await Read(asAlpha, bucket, obj)).Item1, "OK", description: "GetObject by the pinned session");
        var got = await Read(asAlpha, bucket, obj);
        Ensure(Py.Equal(got, ("OK", body)), $"the pinned session must read the exact bytes; got {Py.Repr(got.Item1)}");

        // The negative: same role, same minting user, different session name.
        await Settle(
            async () => (await Read(asBeta, bucket, obj)).Item1,
            "AccessDenied",
            description: "GetObject by a second session of the same role with a different name");

        // Same session NAME, freshly minted credential: admitted, because the ARN matches.
        var alpha2 = await Assume(stsAsUser, roleArn, "alpha");
        var asAlpha2 = SessionS3(alpha2);
        Ensure(alpha2.AssumedRoleUser.Arn == pinned, $"re-minted alpha ARN {Py.Repr(alpha2.AssumedRoleUser)}");
        Ensure(alpha2.Credentials.AccessKeyId != alpha.Credentials.AccessKeyId, "the re-minted alpha session must carry a different access key");
        var betaDenied = $"User: arn:aws:sts::{account}:assumed-role/{roleName}/beta is not authorized to perform: s3:GetObject on resource: \"arn:aws:s3:::{bucket}/{obj}\" because no identity-based policy allows the s3:GetObject action";

        foreach (var i in Enumerable.Range(0, 3))
        {
            var trio = (await Read(asAlpha, bucket, obj), await Read(asAlpha2, bucket, obj), await Read(asBeta, bucket, obj));
            Ensure(
                (new[] { trio.Item1, trio.Item2, trio.Item3 }.Select(t => t.Item1).ToList()).SequenceEqual(["OK", "OK", "AccessDenied"]) && Py.Equal(
                    (trio.Item1, trio.Item2),
                    (("OK", body), ("OK", body))),
                $"sample {i}: (alpha, re-minted alpha, beta) were {Py.Repr(new[]
                {
                    trio.Item1,
                    trio.Item2,
                    trio.Item3,
                }.Select(t => t.Item1).ToList())}; expected ['OK', 'OK', 'AccessDenied']");
            var betaMessage = trio.Item3.Item2;
            Ensure(Py.Equal(betaMessage, betaDenied), $"sample {i}: expected message {Py.Repr(betaDenied)}, got {Py.Repr(betaMessage)}");
        }

        Ensure(
            ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []).Count == 0,
            "role grew an inline policy");
        Ensure(
            Py.Equal(
                ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []),
                Array.Empty<object>()),
            "role grew an attached policy; the bucket policy would not be the only grant");
    }

    /// <summary>
    /// The captured AWS error code, or a sentinel that cannot be mistaken for one on success.
    /// </summary>
    private static async Task<string> ErrorCode(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc.ErrorCode;
        }

        return "UNEXPECTED_SUCCESS";
    }

    /// <summary>
    /// 'OK' when the real signed call succeeds, else its exact AWS error code.
    /// </summary>
    private static async Task<string> Outcome(Func<Task<PutBucketPolicyResponse>> fn)
    {
        var code = await ErrorCode(fn);
        return code == "UNEXPECTED_SUCCESS" ? "OK" : code;
    }

    /// <summary>
    /// Poll until probe() returns `want` on `streak` CONSECUTIVE calls. IAM is eventually consistent and
    /// exposes no API that reports a key or a grant as effective, so the operation is its own observable.
    /// Settling on the EXACT outcome means a not-yet-live access key (InvalidAccessKeyId) can never be read
    /// as the authorization verdict.
    /// </summary>
    private static async Task<List<string>> Settle(Func<Task<string>> probe, string want, string description, int streak = 3, int timeoutS = 120, int intervalS = 2)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        List<string> seen = [];
        var run = 0;

        while (true)
        {
            var got = await probe();
            seen.Add(got);
            run = got == want ? run + 1 : 0;

            if (run >= streak)
            {
                return seen;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail(
                    $"{description}: wanted {Py.Repr(want)} {streak}x in a row within {timeoutS}s; last observations {Py.Repr(seen.TakeLast(12).ToList())}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    private static string Policy(params JsonNode?[] statements)
    {
        return Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = ToJson(statements.ToList()) });
    }

    /// <summary>
    /// Undo everything a check may have hung on a user, then delete it.
    /// </summary>
    private static async Task PurgeUser(AmazonIdentityManagementServiceClient iam, string user)
    {
        foreach (var fn in new[]
        {
            async () =>
            {
                foreach (var p in ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user })).PolicyNames ?? []))
                {
                    await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = p });
                }
            },
            async () =>
            {
                foreach (var p in ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = user })).AttachedPolicies ?? []))
                {
                    await iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = user, PolicyArn = p.PolicyArn });
                }
            },
            async () =>
            {
                foreach (var k in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })).AccessKeyMetadata ?? []))
                {
                    await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = k.AccessKeyId });
                }
            },
        })
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = user });
    }

    private static AWSCredentials Creds(string keyId, string secret, string? token = null)
    {
        return token is null ? new BasicAWSCredentials(keyId, secret) : new SessionAWSCredentials(keyId, secret, token);
    }

    /// <summary>
    /// A fresh user whose ONLY permission is sts:AssumeRole on `role_name`; returns (arn, creds).
    /// </summary>
    private static async Task<(string, AWSCredentials)> MintAssumer(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string account, string userName, string roleName)
    {
        var arn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = ResTags })).User.Arn;
        ctx.OnCleanup(() => PurgeUser(iam, userName));
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = userName,
            PolicyName = "assume-only",
            PolicyDocument = Policy(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "sts:AssumeRole",
                ["Resource"] = $"arn:aws:iam::{account}:role/{roleName}",
            }),
        });
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        return (arn, Creds(key.AccessKeyId, key.SecretAccessKey));
    }

    /// <summary>
    /// A role trusted by this account (so an identity Allow is what admits the assumer), with NO
    /// permissions policy: whatever a session of it can do on S3 comes from the bucket policy.
    /// </summary>
    private static async Task<string> BareRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string account, string roleName)
    {
        var arn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Policy(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
            Tags = ResTags,
        })).Role.Arn;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));
        return arn;
    }

    /// <summary>
    /// AssumeRole with a bounded AccessDenied retry at FIRST USE (IAM propagation), nowhere else.
    /// </summary>
    private static async Task<AssumeRoleResponse> Assume(AmazonSecurityTokenServiceClient stsAsUser, string roleArn, string sessionName)
    {
        var deadline = FidelityTime.Monotonic() + 90;

        while (true)
        {
            try
            {
                return await stsAsUser.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = roleArn,
                    RoleSessionName = sessionName,
                    DurationSeconds = 900,
                });
            }
            catch (AmazonServiceException exc)
            {
                var code = exc.ErrorCode;

                if (code is "AccessDenied" or "InvalidClientTokenId" && FidelityTime.Monotonic() < deadline)
                {
                    await FidelityTime.Delay(TimeSpan.FromSeconds(3));
                    continue;
                }

                throw;
            }
        }
    }

    private static async Task Bucket(FidelityContext ctx, AmazonS3Client s3, string name)
    {
        var create = new PutBucketRequest { BucketName = name };

        if (ctx.Region != "us-east-1")
        {
            create.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(create);

        async Task Drop()
        {
            await S3Fidelity.EmptyAndDelete(s3, name);
        }

        ctx.OnCleanup(Drop);
        // Tag after registering teardown so a failed PutBucketTagging cannot leave the bucket without
        // cleanup. CreateBucket takes no Tags parameter, so this has to be a second call.
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = S3Tags(ResTags) });
    }

    /// <summary>
    /// ("OK", body bytes) on success, else (Error.Code, Error.Message).
    /// </summary>
    private static async Task<(string, object)> Read(AmazonS3Client client, string bucket, string key)
    {
        try
        {
            return ("OK", await S3Fidelity.GetBytes(client, bucket, key));
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode, err.Message);
        }
    }
}
