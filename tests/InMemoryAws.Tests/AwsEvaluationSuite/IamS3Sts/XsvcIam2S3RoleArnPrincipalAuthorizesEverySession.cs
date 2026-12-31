// Translated from behavioral/iam__s3__sts/check_xsvc_iam_2_s3_role_arn_principal_authorizes_every_session.py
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

/// <summary>iam__s3__sts.xsvc-iam-2-s3-role-arn-principal-authorizes-every-session</summary>
[Category("AwsEvaluationSuite")]
public sealed class XsvcIam2S3RoleArnPrincipalAuthorizesEverySession
{
    private const string Check = "xsvc-iam-2-s3-role-arn-principal-authorizes-every-session";

    // Tags that attribute any leftover resource to this check.
    private static readonly List<IamTag> ResTags =
    [
        new IamTag { Key = "sim2real", Value = "true" },
        new IamTag { Key = "sim2real:check", Value = Check },
    ];

    /// <summary>
    /// A bucket policy naming a role ARN authorizes every session of that role (any name, minted before or
    /// after the policy), while the same-account assuming user is refused AccessDenied. Reference:
    /// https://docs.aws.amazon.com/AmazonS3/latest/userguide/s3-bucket-user-policy-specifying-principal-intro.html
    /// </summary>
    [Test]
    [DisplayName("iam__s3__sts.xsvc-iam-2-s3-role-arn-principal-authorizes-every-session")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var s3 = ctx.S3;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var baseValue = FidelityContext.UniqueName("sim2real-xsvc-s3sts-ra-");
        var roleName = baseValue;
        var userName = $"{baseValue}-u";
        var bucket = baseValue.ToLowerInvariant();
        var obj = "granted/probe.bin";
        var body = Enumerable.Repeat(Guid.NewGuid().ToByteArray(), 8).SelectMany(x => x).ToArray();

        await Bucket(ctx, s3, bucket);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = obj, InputStream = new MemoryStream(body) });
        var roleArn = await BareRole(ctx, iam, account, roleName);
        var (userArn, userCreds) = await MintAssumer(ctx, iam, account, userName, roleName);
        var stsAsUser = ctx.StsClient(credentials: userCreds);

        var alpha = await Assume(stsAsUser, roleArn, "alpha");
        var beta = await Assume(stsAsUser, roleArn, "beta");

        var bucketPolicy = Policy(new JsonObject
        {
            ["Sid"] = "RoleArnPrincipal",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = roleArn },
            ["Action"] = "s3:GetObject",
            ["Resource"] = $"arn:aws:s3:::{bucket}/*",
        });
        // A just-created role can be refused as "Invalid principal" until it propagates to S3.
        // The policy goes in before any read: S3 can serve a stale "no policy" denial for 30 s or more
        // to principals that read before it existed.
        await Settle(
            () => Outcome(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = bucketPolicy })),
            "OK",
            description: "PutBucketPolicy naming the role ARN",
            streak: 1);

        AmazonS3Client SessionS3(AssumeRoleResponse resp)
        {
            var c = resp.Credentials;
            return ctx.S3Client(credentials: Creds(c.AccessKeyId, c.SecretAccessKey, c.SessionToken));
        }

        var asAlpha = SessionS3(alpha);
        var asBeta = SessionS3(beta);
        await Settle(async () => (await Read(asAlpha, bucket, obj)).Item1, "OK", description: "GetObject by session 'alpha'");
        var gamma = await Assume(stsAsUser, roleArn, "gamma-minted-after-the-policy");
        var asGamma = SessionS3(gamma);

        foreach (var (label, client) in new[] { ("alpha", asAlpha), ("beta", asBeta), ("gamma", asGamma) })
        {
            var got = await Read(client, bucket, obj);
            Ensure(Py.Equal(got, ("OK", body)), $"session {Py.Repr(label)} must read the exact bytes; got {Py.Repr(got.Item1)}");
        }

        List<AssumeRoleResponse> sessions = [alpha, beta, gamma];
        var arns = sessions.Select(s => s.AssumedRoleUser.Arn).ToList();
        var keys = sessions.Select(s => s.Credentials.AccessKeyId).ToHashSet();
        var want = new[]
        {
            "alpha",
            "beta",
            "gamma-minted-after-the-policy",
        }.Select(n => $"arn:aws:sts::{account}:assumed-role/{roleName}/{n}").ToList();
        Ensure(arns.SequenceEqual(want), $"assumed-role ARNs were {Py.Repr(arns)}, expected {Py.Repr(want)}");
        Ensure(keys.Count == 3, $"three sessions must carry three distinct access keys; got {Py.Repr(keys)}");

        // The minting user is NOT the role: the same GetObject under its own key is refused.
        var asUser = ctx.S3Client(credentials: userCreds);
        await Settle(
            async () => (await Read(asUser, bucket, obj)).Item1,
            "AccessDenied",
            description: "GetObject by the assuming user, whom the bucket policy does not name");

        foreach (var i in Enumerable.Range(0, 3))
        {
            var pair = ((await Read(asAlpha, bucket, obj)).Item1, await Read(asUser, bucket, obj));
            Ensure(
                Py.Equal(pair, ("OK", ("AccessDenied", DeniedMessage(userArn, bucket, obj)))),
                $"sample {i}: (role session, assuming user) were {Py.Repr(pair)}");
        }

        Ensure(
            ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []).Count == 0,
            "role grew an inline policy");
        Ensure(
            Py.Equal(
                ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []),
                Array.Empty<object>()),
            "role grew an attached policy; the bucket policy would not be the only grant");
        Ensure(userArn.EndsWith($":user/{userName}", StringComparison.Ordinal), $"unexpected user ARN {Py.Repr(userArn)}");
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
    /// Poll until probe() returns `want` on `streak` consecutive calls (IAM is eventually consistent);
    /// settling on the exact outcome keeps InvalidAccessKeyId from reading as a verdict.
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
        // Tagged after teardown is registered so a throttled PutBucketTagging cannot strand the bucket.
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

    /// <summary>
    /// S3's exact implicit-deny message for a same-account IAM user's GetObject.
    /// </summary>
    private static string DeniedMessage(string userArn, string bucket, string key)
    {
        return $"User: {userArn} is not authorized to perform: s3:GetObject on resource: \"arn:aws:s3:::{bucket}/{key}\" because no identity-based policy allows the s3:GetObject action";
    }
}
