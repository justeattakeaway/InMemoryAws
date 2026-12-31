// Translated from behavioral/iam__s3__sts/check_xsvc_iam_2_s3_same_name_user_arn_principal_does_not_admit_role_session_denied.py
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

/// <summary>iam__s3__sts.xsvc-iam-2-s3-same-name-user-arn-principal-does-not-admit-role-session-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class XsvcIam2S3SameNameUserArnPrincipalDoesNotAdmitRoleSessionDenied
{
    private const string Check = "xsvc-iam-2-s3-same-name-user-arn-principal-does-not-admit-role-session-denied";

    // Tags that attribute any resource left behind to this check.
    private static readonly List<IamTag> ResTags =
    [
        new IamTag { Key = "sim2real", Value = "true" },
        new IamTag { Key = "sim2real:check", Value = Check },
    ];

    /// <summary>
    /// Bucket-policy principals match on the full ARN, not the trailing name: with a user and a role both
    /// named N, a session of role N reads only the role-granted prefix and user N only the user-granted
    /// prefix; each cross read is refused with exactly AccessDenied.
    /// </summary>
    [Test]
    [DisplayName("iam__s3__sts.xsvc-iam-2-s3-same-name-user-arn-principal-does-not-admit-role-session-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var s3 = ctx.S3;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var name = FidelityContext.UniqueName("sim2real-xsvc-s3sts-sn-");
        var bucket = name.ToLowerInvariant();
        var roleObj = "role-granted/probe.bin";
        var userObj = "user-granted/probe.bin";
        var roleBody = Enumerable.Repeat(Guid.NewGuid().ToByteArray(), 8).SelectMany(x => x).ToArray();
        var userBody = Enumerable.Repeat(Guid.NewGuid().ToByteArray(), 8).SelectMany(x => x).ToArray();

        await Bucket(ctx, s3, bucket);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = roleObj, InputStream = new MemoryStream(roleBody) });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = userObj, InputStream = new MemoryStream(userBody) });
        var roleArn = await BareRole(ctx, iam, account, name);
        var (userArn, userCreds) = await MintAssumer(ctx, iam, account, name, name);
        Ensure(
            (roleArn, userArn) == ($"arn:aws:iam::{account}:role/{name}", $"arn:aws:iam::{account}:user/{name}"),
            $"user and role must share the name {Py.Repr(name)}; got {Py.Repr(userArn)} and {Py.Repr(roleArn)}");
        var stsAsUser = ctx.StsClient(credentials: userCreds);
        var session = await Assume(stsAsUser, roleArn, "probe");

        JsonNode? Grant(string sid, string principal, string prefix)
        {
            return new JsonObject
            {
                ["Sid"] = sid,
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = principal },
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/{prefix}/*",
            };
        }

        var bucketPolicy = Policy(Grant("RoleArn", roleArn, "role-granted"), Grant("UserArn", userArn, "user-granted"));
        // A just-created principal can be refused as "Invalid principal" until it propagates to S3.
        await Settle(
            () => Outcome(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = bucketPolicy })),
            "OK",
            description: "PutBucketPolicy naming user/N and role/N",
            streak: 1);

        var c = session.Credentials;
        var asSession = ctx.S3Client(credentials: Creds(c.AccessKeyId, c.SecretAccessKey, c.SessionToken));
        var asUser = ctx.S3Client(credentials: userCreds);

        // Positive controls first: each principal reads the prefix granted to ITS OWN ARN.
        await Settle(async () => (await Read(asSession, bucket, roleObj)).Item1, "OK", description: "GetObject role-granted/ by the role N session");
        await Settle(async () => (await Read(asUser, bucket, userObj)).Item1, "OK", description: "GetObject user-granted/ by user N");

        // The negatives: the same-named principal's statement does not admit the other.
        await Settle(
            async () => (await Read(asSession, bucket, userObj)).Item1,
            "AccessDenied",
            description: "GetObject user-granted/ (Principal user/N) by the role N session");
        await Settle(
            async () => (await Read(asUser, bucket, roleObj)).Item1,
            "AccessDenied",
            description: "GetObject role-granted/ (Principal role/N) by user N");

        foreach (var i in Enumerable.Range(0, 3))
        {
            var grid = new Dictionary<string, (string, byte[]?)>
            {
                ["session->role-granted"] = await Read(asSession, bucket, roleObj),
                ["session->user-granted"] = await Read(asSession, bucket, userObj),
                ["user->user-granted"] = await Read(asUser, bucket, userObj),
                ["user->role-granted"] = await Read(asUser, bucket, roleObj),
            };
            Ensure(
                Py.Equal(
                    grid,
                    new Dictionary<string, (string, byte[]?)>
                    {
                        ["session->role-granted"] = ("OK", roleBody),
                        ["session->user-granted"] = ("AccessDenied", null),
                        ["user->user-granted"] = ("OK", userBody),
                        ["user->role-granted"] = ("AccessDenied", null),
                    }),
                $"sample {i}: {Py.Repr((grid.Select(x => (x.Key, x.Value))).ToDictionary(pair => pair.Item1, pair => pair.Item2.Item1))}");
        }

        Ensure(session.AssumedRoleUser.Arn == $"arn:aws:sts::{account}:assumed-role/{name}/probe", $"session ARN {Py.Repr(session.AssumedRoleUser)}");
        Ensure(
            ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = name })).PolicyNames ?? []).Count == 0,
            "role grew an inline policy");
        Ensure(
            ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = name })).PolicyNames ?? []).SequenceEqual(["assume-only"]),
            "user N must hold only its sts:AssumeRole policy; S3 access must come from the bucket policy");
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

    private static async Task<(string, byte[]?)> Read(AmazonS3Client client, string bucket, string key)
    {
        try
        {
            return ("OK", await S3Fidelity.GetBytes(client, bucket, key));
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, null);
        }
    }
}
