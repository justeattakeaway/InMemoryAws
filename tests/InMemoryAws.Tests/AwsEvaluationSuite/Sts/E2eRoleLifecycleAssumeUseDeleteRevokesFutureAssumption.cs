// Translated from behavioral/sts/check_e2e_role_lifecycle_assume_use_delete_revokes_future_assumption.py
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
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.e2e-role-lifecycle-assume-use-delete-revokes-future-assumption</summary>
[Category("AwsEvaluationSuite")]
public sealed class E2eRoleLifecycleAssumeUseDeleteRevokesFutureAssumption
{
    private const string Check = "e2e-role-lifecycle-assume-use-delete-revokes-future-assumption";

    private const int DurationS = 900;
    private const int ExpirySlackS = 120;
    private const string TagKey = "sim2real-team";
    private const string TagValue = "journey";
    private static readonly byte[] Body = Encoding.ASCII.GetBytes(Repeat("written-with-assumed-role-credentials\n", 32));
    // : What an error probe answers while the call still succeeds.
    private static readonly (string, string, int)? Succeeded = ("succeeded", "the call succeeded", 200);

    /// <summary>
    /// Temporary credentials from AssumeRole and GetSessionToken have AWS's shape and identity and sign
    /// real S3 work; deleting the role refuses new sessions while an issued one still resolves.
    /// </summary>
    [Test]
    [DisplayName("sts.e2e-role-lifecycle-assume-use-delete-revokes-future-assumption")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var s3 = ctx.S3;
        var account = ctx.Account;

        var baseIdentity = await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(baseIdentity.Account == account, $"GetCallerIdentity reports account {Py.Repr(baseIdentity.Account)}, expected {Py.Repr(account)}");
        // Every expected ARN carries the caller's own partition, never a literal 'aws'.
        var partition = baseIdentity.Arn.Split(":").ToList()[1];

        // --- CreateRole trusted by this account, allowed to tag sessions and to use one bucket.
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        var bucket = FidelityContext.UniqueName("sim2real-behav-sts-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{account}:root" },
                ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
            }),
        };
        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(() => DeleteRoleIfExists(iam, roleName));
        var roleArn = created.Arn;
        Ensure(roleArn == $"arn:{partition}:iam::{account}:role/{roleName}", roleArn);
        var roleId = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.RoleId;
        Ensure(roleId == created.RoleId, $"GetRole RoleId {Py.Repr(roleId)} differs from CreateRole's {Py.Repr(created.RoleId)}");
        JsonNode? permissions = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("s3:CreateBucket", "s3:PutObject"),
                ["Resource"] = new JsonArray($"arn:{partition}:s3:::{bucket}", $"arn:{partition}:s3:::{bucket}/*"),
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "sim2real-bucket",
            PolicyDocument = Dumps(permissions),
        });
        ctx.OnCleanup(() => DeleteRolePolicyIfExists(iam, roleName, "sim2real-bucket"));

        // --- AssumeRole with a duration and a session tag (IAM trust is eventually consistent).
        var session = FidelityContext.UniqueName("sess-");
        var assumed = await Poll(
            () => TryAssume(
                sts,
                new AssumeRoleRequest
                {
                    RoleArn = roleArn,
                    RoleSessionName = session,
                    DurationSeconds = DurationS,
                    Tags = [new StsTag { Key = TagKey, Value = TagValue }],
                }),
            r => r is not null,
            timeoutS: 90,
            intervalS: 3,
            what: "the new role becomes assumable");
        var creds = assumed!.Credentials;
        AssertTemporaryCredentials(creds, "AssumeRole");
        var expectedArn = $"arn:{partition}:sts::{account}:assumed-role/{roleName}/{session}";
        var expectedUserId = $"{roleId}:{session}";
        var user = assumed!.AssumedRoleUser;
        Ensure(user.Arn == expectedArn, $"AssumedRoleUser.Arn {Py.Repr(user.Arn)}, expected {Py.Repr(expectedArn)}");
        Ensure(
            user.AssumedRoleId == expectedUserId,
            $"AssumedRoleUser.AssumedRoleId {Py.Repr(user.AssumedRoleId)}, expected <RoleId>:<session> {Py.Repr(expectedUserId)}");

        // --- The temporary credentials sign real calls against the same target.
        var tempSts = ctx.StsClient(credentials: creds);
        var tempS3 = ctx.S3Client(credentials: creds);
        var ident = await tempSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(ident.Arn == expectedArn, $"session GetCallerIdentity Arn {Py.Repr(ident.Arn)}");
        Ensure(ident.UserId == expectedUserId, $"session GetCallerIdentity UserId {Py.Repr(ident.UserId)}");
        Ensure(ident.Account == account, $"session GetCallerIdentity Account {Py.Repr(ident.Account)}");

        var createKwargs = new PutBucketRequest { BucketName = bucket };

        if (ctx.Region != "us-east-1")
        {
            createKwargs.BucketRegionName = ctx.Region;
        }

        // An inline role policy is eventually consistent for a session already issued.
        await Poll(
            () => TryS3(() => tempS3.PutBucketAsync(createKwargs)),
            ok => ok == true,
            timeoutS: 90,
            intervalS: 3,
            what: "the session can create its bucket");
        ctx.OnCleanup(() => DeleteBucketIfExists(s3, bucket));
        var put = await tempS3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "journey.txt",
            InputStream = new MemoryStream(Body),
        });
        Ensure(!string.IsNullOrEmpty(put.ETag), "PutObject with session credentials returned no ETag");
        var got = await S3Fidelity.GetBytes(s3, bucket, "journey.txt");
        Ensure(
            Py.Equal(got, Body),
            $"the object written with session credentials reads back {got.Length} bytes with the base credentials, expected the {Body.Length} bytes written");
        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = "journey.txt" });
        await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
        var (code, msg, status) = (await Poll(
            () => HeadBucketError(s3, bucket),
            r => r != Succeeded,
            timeoutS: 30,
            intervalS: 2,
            what: "the deleted bucket is gone"))!.Value;
        // A HEAD refusal has no body: the .NET SDK reads the status as the code, and words its own message.
        Ensure(
            code == "NotFound" && status == 404,
            $"HeadBucket on the deleted bucket answered {Py.Repr(code)}/{Py.Repr(msg)} HTTP {Py.Repr(status)}, expected 404 Not Found");

        // --- GetSessionToken with the base credentials: usable temporary credentials, same principal.
        var token = (await sts.GetSessionTokenAsync(new GetSessionTokenRequest { DurationSeconds = DurationS })).Credentials;
        AssertTemporaryCredentials(token, "GetSessionToken");
        var tokenIdent = await ctx.StsClient(credentials: token).GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            (tokenIdent.Arn, tokenIdent.UserId, tokenIdent.Account) == (baseIdentity.Arn, baseIdentity.UserId, baseIdentity.Account),
            $"GetSessionToken credentials resolve to {Py.Repr(tokenIdent)}, expected {Py.Repr(baseIdentity)}");

        // --- Delete the role: it is gone, and a new AssumeRole on it is refused.
        await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = "sim2real-bucket" });
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        var gone = await Poll(
            () => GetRoleError(iam, roleName),
            r => r != Succeeded,
            timeoutS: 30,
            intervalS: 2,
            what: "GetRole refuses the deleted role");
        var roleGone = ("NoSuchEntity", $"The role with name {roleName} cannot be found.");
        Ensure(
            (gone!.Value.Item1, gone!.Value.Item2) == roleGone && 400 <= gone!.Value.Item3 && gone!.Value.Item3 < 500,
            $"GetRole on the deleted role answered {Py.Repr(gone)}, expected {Py.Repr(roleGone)} and 4xx");
        // Bounded well inside a 60 s first pass, so a target that never revokes fails here.
        (code, var message, status) = (await Poll(
            () => AssumeOutcome(sts, roleArn, FidelityContext.UniqueName("sess2-")),
            r => r != Succeeded,
            timeoutS: 35,
            intervalS: 2,
            what: "AssumeRole on the deleted role is refused"))!.Value;
        var denied = ("AccessDenied", $"User: {baseIdentity.Arn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}");
        Ensure(denied == (code, message), $"AssumeRole on a deleted role answered {Py.Repr((code, message))}, expected {Py.Repr(denied)}");
        Ensure(400 <= status && status < 500, $"refusal was HTTP {Py.Repr(status)}, not 4xx");

        // --- The session issued before the deletion still resolves.
        var after = await tempSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            (after.Arn, after.UserId, after.Account) == (expectedArn, expectedUserId, account),
            $"the issued session resolves to {Py.Repr(after)} after the role was deleted");
    }

    private static void AssertTemporaryCredentials(Credentials creds, string op)
    {
        // The key-id prefix is an AWS encoding detail no client reads; only its presence is graded.
        Ensure((creds.AccessKeyId ?? "").Length >= 16, $"{Py.Str(op)} returned no usable AccessKeyId");
        Ensure(!string.IsNullOrEmpty(creds.SecretAccessKey), $"{Py.Str(op)} returned an empty SecretAccessKey");
        Ensure(!string.IsNullOrEmpty(creds.SessionToken), $"{Py.Str(op)} returned an empty SessionToken");
        var expiration = At(creds.Expiration);
        var remaining = (expiration - FidelityTime.UtcNow).TotalSeconds;
        Ensure(
            Math.Abs(remaining - DurationS) <= ExpirySlackS,
            $"{Py.Str(op)} Expiration is {remaining:F0}s from now, expected {DurationS}s +/- {ExpirySlackS}s");
    }

    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> done, double timeoutS, double intervalS, string what)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T last = default!;

        while (FidelityTime.Monotonic() < deadline)
        {
            last = await probe();

            if (done(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"timed out after {timeoutS}s waiting until {what}; last={Py.Repr(last)}");
    }

    /// <summary>
    /// AssumeRole's response, or None while the new trust is still propagating (AccessDenied).
    /// </summary>
    private static async Task<AssumeRoleResponse?> TryAssume(AmazonSecurityTokenServiceClient sts, AssumeRoleRequest kwargs)
    {
        try
        {
            return await sts.AssumeRoleAsync(kwargs);
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode == "AccessDenied")
            {
                return null;
            }

            throw;
        }
    }

    /// <summary>
    /// True once the call succeeds; False while the session's new policy is propagating.
    /// </summary>
    private static async Task<bool?> TryS3(Func<Task> call)
    {
        try
        {
            await call();
            return true;
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode == "AccessDenied")
            {
                return false;
            }

            throw;
        }
    }

    /// <summary>
    /// (code, message, HTTP status) once AssumeRole is refused; _SUCCEEDED while it succeeds.
    /// </summary>
    private static async Task<(string, string, int)?> AssumeOutcome(AmazonSecurityTokenServiceClient sts, string roleArn, string session)
    {
        try
        {
            await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = session });
        }
        catch (AmazonServiceException e)
        {
            var err = e;
            return (err.ErrorCode, err.Message, (int)e.StatusCode);
        }

        return Succeeded;
    }

    /// <summary>
    /// (code, message, HTTP status) of GetRole's error, or _SUCCEEDED while the role reads back.
    /// </summary>
    private static async Task<(string, string, int)?> GetRoleError(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
            return Succeeded;
        }
        catch (AmazonServiceException e)
        {
            var err = e;
            return (err.ErrorCode, err.Message, (int)e.StatusCode);
        }
    }

    /// <summary>
    /// (code, message, HTTP status) of HeadBucket's error, or _SUCCEEDED while the bucket exists.
    /// </summary>
    private static async Task<(string, string, int)?> HeadBucketError(AmazonS3Client s3, string bucket)
    {
        try
        {
            await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket });
            return Succeeded;
        }
        catch (AmazonServiceException e)
        {
            var err = e;
            return (err.ErrorCode, err.Message, (int)e.StatusCode);
        }
    }

    private static async Task DeleteRolePolicyIfExists(AmazonIdentityManagementServiceClient iam, string roleName, string policyName)
    {
        try
        {
            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName });
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    private static async Task DeleteRoleIfExists(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    private static async Task DeleteBucketIfExists(AmazonS3Client s3, string bucket)
    {
        try
        {
            await foreach (var page in s3.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = bucket }).Responses)
            {
                foreach (var obj in (page.S3Objects ?? []))
                {
                    await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = obj.Key });
                }
            }

            await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode != "NoSuchBucket")
            {
                throw;
            }
        }
    }
}
