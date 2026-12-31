// Translated from behavioral/iam__s3__sts/check_s3_sts_session_credentials_object_roundtrip.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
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

/// <summary>iam__s3__sts.s3-sts-session-credentials-object-roundtrip</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3StsSessionCredentialsObjectRoundtrip
{
    private const string Check = "s3-sts-session-credentials-object-roundtrip";

    private static readonly List<IamTag> ResTags =
    [
        new IamTag { Key = "sim2real:managed", Value = "true" },
        new IamTag { Key = "sim2real:check", Value = Check },
    ];
    // Not a constant: the SDK's analyzer misreads a constant path as an invalid one.
    private static readonly string RolePath = "/sim2real/";
    // Bounded convergence for IAM propagation (trust policy, then the role's permissions).
    private const double PropagateS = 120.0;

    // Bounded convergence for a delete to reach its terminal not-found answer (the default service
    // class budget); a deadline, never an assertion on elapsed time.
    private const double GoneS = 120.0;

    /// <summary>
    /// PutObject under AssumeRole session credentials, then the base identity reads identical bytes and
    /// ETag; the session's GetCallerIdentity is the assumed-role ARN in ctx.account.
    /// </summary>
    [Test]
    [DisplayName("iam__s3__sts.s3-sts-session-credentials-object-roundtrip")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var sts = ctx.Sts;

        var bucket = FidelityContext.UniqueName("sim2real-s3sts-");
        var create = new PutBucketRequest { BucketName = bucket };
        // us-east-1 rejects an explicit LocationConstraint; every other region requires it.
        if (ctx.Region != "us-east-1")
        {
            create.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(create);
        ctx.OnCleanup(Tolerant(() => EmptyAndDelete(s3, bucket), "NoSuchBucket"));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = S3Tags(ResTags) });

        var roleName = FidelityContext.UniqueName("sim2real-s3sts-role-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            Path = RolePath,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = ResTags,
        })).Role.Arn;
        ctx.OnCleanup(() => DeleteRole(iam, roleName));
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "object-rw",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = new JsonArray("s3:PutObject", "s3:GetObject", "s3:DeleteObject"),
                        ["Resource"] = $"arn:aws:s3:::{bucket}/*",
                    },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = $"arn:aws:s3:::{bucket}" }),
            }),
        });

        var session = FidelityContext.UniqueName("sim2real-s3sts-");
        var creds = await Assume(sts, roleArn, session);
        var sS3 = ctx.S3Client(credentials: creds);
        var sSts = ctx.StsClient(credentials: creds);

        var who = await sSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        var partition = roleArn.Split(":").ToList()[1];
        var wantArn = $"arn:{partition}:sts::{ctx.Account}:assumed-role/{roleName}/{session}";
        Ensure(who.Arn == wantArn, $"session GetCallerIdentity Arn: expected {Py.Repr(wantArn)}, got {Py.Repr(who.Arn)}");
        Ensure(who.Account == ctx.Account, $"session GetCallerIdentity Account: expected {Py.Repr(ctx.Account)}, got {Py.Repr(who.Account)}");

        var key = $"probe/{FidelityContext.UniqueName("obj-")}.bin";
        var body = Encoding.UTF8.GetBytes(FidelityContext.UniqueName("payload-"));
        string etag = (await WithPropagation(() => sS3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(body),
        }))).ETag;
        Ensure(!string.IsNullOrEmpty(etag), "session PutObject returned no ETag");
        var listed = ((await sS3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = key })).S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(listed.SequenceEqual([key]), $"session ListObjectsV2(Prefix=key): expected [{Py.Repr(key)}], got {Py.Repr(listed)}");

        // Independent read under the BASE identity: the same world, not a per-credential partition.
        var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key });
        var data = await S3Fidelity.ReadBody(got);
        Ensure(Py.Equal(data, body), $"base GetObject bytes: expected {Py.Repr(body)}, got {Py.Repr(data.Take(80).ToArray())}");
        Ensure(got.ETag == etag, $"base GetObject ETag: expected {Py.Repr(etag)}, got {Py.Repr(got.ETag)}");

        // Teardown in reverse dependency order, each proven gone.
        await sS3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key });
        await GoneBucket(ctx, bucket);
        await GoneRole(ctx, roleName);
    }

    /// <summary>
    /// (code, HTTP status, message) of a ClientError.
    /// </summary>
    private static (string Code, int Status, string Message) Err(AmazonServiceException exc) => (exc.ErrorCode ?? "", (int)exc.StatusCode, S3CoreFidelity.BotocoreMessage(AwsError.From(exc)) ?? "");

    /// <summary>
    /// `fn()` must fail with one of `codes` at `status` and exactly `message`.
    /// </summary>
    private static async Task Refused(Func<Task> fn, string[] codes, int status, string what, string message)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            var (code, got, msg) = Err(exc);
            Ensure(
                codes.Contains(code) && got == status,
                $"{what}: expected {string.Join("/", codes)} HTTP {status}, got {Py.Repr(code)} HTTP {Py.Repr(got)}: {Py.Repr(Py.Head(msg, 150))}");
            Ensure(msg == message, $"{what}: {code} message: expected {Py.Repr(message)}, got {Py.Repr(msg)}");
            return;
        }

        throw Fail($"{what}: expected {string.Join("/", codes)} HTTP {status}, the call succeeded");
    }

    /// <summary>
    /// Poll `fn` until it reaches the terminal not-found answer, then grade it with `_refused`. A success
    /// while the delete converges is retried; any other error fails at once.
    /// </summary>
    private static async Task PollRefused(Func<Task> fn, string[] codes, int status, string what, string message, double timeoutS = GoneS)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                var (code, _, _) = Err(exc);

                if (codes.Contains(code))
                {
                    await Refused(fn, codes, status, what, message);
                    return;
                }

                throw;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{what}: still readable {timeoutS:F0}s after the delete");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }

    /// <summary>
    /// A teardown that ignores only the given not-found codes (the body already deleted it).
    /// </summary>
    private static Func<Task> Tolerant(Func<Task> fn, params string[] codes)
    {
        async Task RunStep()
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                if (!codes.Contains(Err(exc).Item1))
                {
                    throw;
                }
            }
        }

        return RunStep;
    }

    /// <summary>
    /// The name of every role under the check's path, across all pages of ListRoles.
    /// </summary>
    private static async Task<HashSet<string>> RoleNames(AmazonIdentityManagementServiceClient iam)
    {
        HashSet<string> names = [];
        await foreach (var page in iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = RolePath }).Responses)
        {
            names.UnionWith((page.Roles ?? []).Select(r => r.RoleName));
        }

        return names;
    }

    /// <summary>
    /// AssumeRole, retried only through the trust policy's IAM propagation (AccessDenied).
    /// </summary>
    private static async Task<AWSCredentials> Assume(AmazonSecurityTokenServiceClient sts, string roleArn, string session)
    {
        var deadline = FidelityTime.Monotonic() + PropagateS;

        while (true)
        {
            try
            {
                var c = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = session })).Credentials;
                return c;
            }
            catch (AmazonServiceException exc)
            {
                if (Err(exc).Item1 != "AccessDenied" || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(3.0));
            }
        }
    }

    /// <summary>
    /// `fn()`, retried only while the session's permissions propagate (AccessDenied). Any other error is
    /// the claim failing: the bucket exists in this account and the role allows it, so a not-found means
    /// the session credential reached a different world.
    /// </summary>
    private static async Task<PutObjectResponse> WithPropagation(Func<Task<PutObjectResponse>> fn)
    {
        var deadline = FidelityTime.Monotonic() + PropagateS;

        while (true)
        {
            try
            {
                return await fn();
            }
            catch (AmazonServiceException exc)
            {
                var (code, status, msg) = Err(exc);

                if (code is "AccessDenied" or "InvalidAccessKeyId" && FidelityTime.Monotonic() < deadline)
                {
                    await FidelityTime.Delay(TimeSpan.FromSeconds(3.0));
                    continue;
                }

                throw new FidelityAssertionException(
                    $"session PutObject into this account's bucket failed {Py.Repr(code)} HTTP {Py.Repr(status)}: {Py.Repr(Py.Head(msg, 150))}; the session credential is not acting in ctx.account's world",
                    exc);
            }
        }
    }

    private static async Task EmptyAndDelete(AmazonS3Client s3, string bucket)
    {
        await EmptyBucket(s3, bucket);
        await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
    }

    /// <summary>
    /// Teardown safety net: inline policies first, then the role; already-gone is fine.
    /// </summary>
    private static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            foreach (var p in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []))
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = p });
            }

            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }
        catch (AmazonServiceException exc)
        {
            if (Err(exc).Item1 != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Delete the role; GetRole NoSuchEntity naming it, and ListRoles no longer lists it.
    /// </summary>
    private static async Task GoneRole(FidelityContext ctx, string name)
    {
        var iam = ctx.Iam;
        var listed = await RoleNames(iam);
        Ensure(listed.Contains(name), $"ListRoles(PathPrefix={Py.Repr(RolePath)}) does not list role {name} before the delete");

        foreach (var p in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = name })).PolicyNames ?? []))
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = p });
        }

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
        await PollRefused(
            () => iam.GetRoleAsync(new GetRoleRequest { RoleName = name }),
            ["NoSuchEntity"],
            404,
            $"GetRole {name}",
            $"The role with name {name} cannot be found.");
        listed = await RoleNames(iam);
        Ensure(!listed.Contains(name), $"ListRoles still lists deleted role {name}");
    }

    private static async Task GoneBucket(FidelityContext ctx, string bucket)
    {
        var s3 = ctx.S3;
        await EmptyBucket(s3, bucket);
        await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
        // HeadBucket has no body: the code is the bare status.
        await PollRefused(
            () => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }),
            ["404", "NoSuchBucket", "NotFound"],
            404,
            $"HeadBucket {bucket}",
            "Not Found");
        var names = ((await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = bucket })).Buckets ?? []).Select(b => b.BucketName).ToHashSet();
        Ensure(!names.Contains(bucket), $"ListBuckets still lists deleted bucket {bucket}");
        Func<Task<PutObjectResponse>> put = () => s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "gone",
            InputStream = new MemoryStream("x"u8.ToArray()),
        });
        await Refused(put, ["NoSuchBucket"], 404, $"PutObject {bucket}", "The specified bucket does not exist");
        // S3's NoSuchBucket names the bucket in its own BucketName field.
        var named = await S3CoreFidelity.RawErrorDetail(ctx, HttpMethod.Put, $"{bucket}/gone", "x", "BucketName");
        Ensure(named == bucket, $"PutObject NoSuchBucket BucketName: expected {Py.Repr(bucket)}, got {Py.Repr(named)}");
    }

    private static async Task EmptyBucket(AmazonS3Client s3, string bucket)
    {
        await foreach (var page in s3.Paginators.ListVersions(new ListVersionsRequest { BucketName = bucket }).Responses)
        {
            var objs = (page.Versions ?? []).Select(o => new KeyVersion
            {
                Key = o.Key,
                VersionId = o.VersionId,
            }).ToList();

            if (objs.Count > 0)
            {
                await s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = objs, Quiet = true });
            }
        }
    }
}
