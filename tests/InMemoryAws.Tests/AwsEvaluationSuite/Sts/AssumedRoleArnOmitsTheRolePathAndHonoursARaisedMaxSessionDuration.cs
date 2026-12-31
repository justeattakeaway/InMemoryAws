// Translated from behavioral/sts/check_assumed_role_arn_omits_the_role_path_and_honours_a_raised_max_session_duration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Security.Cryptography;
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
using S3Tag = Amazon.S3.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assumed-role-arn-omits-the-role-path-and-honours-a-raised-max-session-duration</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumedRoleArnOmitsTheRolePathAndHonoursARaisedMaxSessionDuration
{
    private const string Check = "assumed-role-arn-omits-the-role-path-and-honours-a-raised-max-session-duration";

    private const int MaxSessionS = 7200;
    private const int ExpirySlackS = 120;
    private const string Key = "reports/q4/\u00fc-data.bin";
    // : What an error probe answers while the call still succeeds.
    private static readonly (string, string, int)? Succeeded = ("succeeded", "the call succeeded", 200);

    /// <summary>
    /// A role under a nested path with a raised MaxSessionDuration issues a session for the full duration
    /// whose assumed-role ARN drops the path, refuses one second more, signs S3 work the base principal
    /// reads back byte-exact, and once deleted refuses AssumeRole naming its pathed ARN.
    /// </summary>
    [Test]
    [DisplayName("sts.assumed-role-arn-omits-the-role-path-and-honours-a-raised-max-session-duration")]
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
        var partition = baseIdentity.Arn.Split(":").ToList()[1];

        var roleName = FidelityContext.UniqueName("sim2real-behav-pathed-");
        var path = $"/team/{FidelityContext.UniqueName("t-")}/svc/";
        var bucket = FidelityContext.UniqueName("sim2real-behav-stsp-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            Path = path,
            MaxSessionDuration = MaxSessionS,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role;
        ctx.OnCleanup(() => DeleteRoleIfExists(iam, roleName));
        var roleArn = created.Arn;
        Ensure(
            roleArn == $"arn:{partition}:iam::{account}:role{path}{roleName}",
            $"CreateRole Arn {Py.Repr(roleArn)} does not carry the path {Py.Repr(path)}");
        var roleId = created.RoleId;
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

        // Session names may carry = , . @ - besides word characters.
        var session = $"svc.{FidelityContext.UniqueName("")}@ops=1,a-b";
        var assumed = await Poll(
            () => TryAssume(sts, new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = session, DurationSeconds = MaxSessionS }),
            r => r is not null,
            timeoutS: 40,
            intervalS: 3,
            what: "the new role becomes assumable");
        var creds = assumed!.Credentials;
        AssertTemporaryCredentials(creds, "AssumeRole", MaxSessionS);
        // The assumed-role ARN names the role without its path.
        var expectedArn = $"arn:{partition}:sts::{account}:assumed-role/{roleName}/{session}";
        var expectedUserId = $"{roleId}:{session}";
        var user = assumed!.AssumedRoleUser;
        Ensure(
            (user.Arn, user.AssumedRoleId) == (expectedArn, expectedUserId),
            $"AssumedRoleUser {Py.Repr(user)}, expected Arn {Py.Repr(expectedArn)} and AssumedRoleId {Py.Repr(expectedUserId)}");

        // One second over the role's MaxSessionDuration is refused.
        var (code, message, status) = (await AssumeOutcome(sts, roleArn, FidelityContext.UniqueName("over-"), MaxSessionS + 1))!.Value;
        var over = ("ValidationError", "The requested DurationSeconds exceeds the MaxSessionDuration set for this role.");
        Ensure(over == (code, message), $"AssumeRole for {MaxSessionS + 1}s answered {Py.Repr((code, message))}, expected {Py.Repr(over)}");
        Ensure(400 <= status && status < 500, $"refusal was HTTP {Py.Repr(status)}, not 4xx");

        var tempSts = ctx.StsClient(credentials: creds);
        var tempS3 = ctx.S3Client(credentials: creds);
        var ident = await FirstIdentity(tempSts);
        Ensure((ident!.Arn, ident!.UserId, ident!.Account) == (expectedArn, expectedUserId, account), $"session GetCallerIdentity {Py.Repr(ident)}");
        var createKwargs = new PutBucketRequest { BucketName = bucket };
        // us-east-1 is the S3 region that refuses an explicit LocationConstraint.
        if (ctx.Region != "us-east-1")
        {
            createKwargs.BucketRegionName = ctx.Region;
        }

        await Poll(
            () => TryS3(() => tempS3.PutBucketAsync(createKwargs)),
            ok => ok == true,
            timeoutS: 40,
            intervalS: 3,
            what: "the session can create its bucket");
        ctx.OnCleanup(() => DeleteBucketIfExists(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new S3Tag { Key = "sim2real", Value = Check }] });
        var body = RandomNumberGenerator.GetBytes(3001);
        await tempS3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(body) });
        var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key });
        var data = await S3Fidelity.ReadBody(got);
        Ensure(
            Py.Equal((got.ContentLength, data), (body.Length, body)),
            $"the object written with session credentials reads back {data.Length} bytes, expected the {body.Length} random bytes written");
        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Key });
        await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });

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
        (code, message, status) = (await Poll(
            () => AssumeOutcome(sts, roleArn, FidelityContext.UniqueName("sess2-"), 900),
            r => r != Succeeded,
            timeoutS: 35,
            intervalS: 2,
            what: "AssumeRole on the deleted role is refused"))!.Value;
        var denied = ("AccessDenied", $"User: {baseIdentity.Arn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}");
        Ensure(denied == (code, message), $"AssumeRole on a deleted role answered {Py.Repr((code, message))}, expected {Py.Repr(denied)}");
        Ensure(400 <= status && status < 500, $"refusal was HTTP {Py.Repr(status)}, not 4xx");

        var after = await tempSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(
            (after.Arn, after.UserId) == (expectedArn, expectedUserId),
            $"the issued session resolves to {Py.Repr(after)} after the role was deleted");
    }

    private static void AssertTemporaryCredentials(Credentials creds, string op, int durationS)
    {
        Ensure((creds.AccessKeyId ?? "").Length >= 16, $"{op} returned no usable AccessKeyId");
        Ensure(!string.IsNullOrEmpty(creds.SecretAccessKey), $"{op} returned an empty SecretAccessKey");
        Ensure(!string.IsNullOrEmpty(creds.SessionToken), $"{op} returned an empty SessionToken");
        var expiration = At(creds.Expiration);
        var remaining = (expiration - FidelityTime.UtcNow).TotalSeconds;
        Ensure(
            Math.Abs(remaining - durationS) <= ExpirySlackS,
            $"{op} Expiration is {remaining:F0}s from now, expected {durationS}s +/- {ExpirySlackS}s");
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
    /// GetCallerIdentity with credentials just issued, retried while the new session token is still
    /// propagating (InvalidClientTokenId).
    /// </summary>
    private static async Task<GetCallerIdentityResponse?> FirstIdentity(AmazonSecurityTokenServiceClient sts)
    {
        async Task<GetCallerIdentityResponse?> Probe()
        {
            try
            {
                return await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            }
            catch (AmazonServiceException e)
            {
                if (e.ErrorCode == "InvalidClientTokenId")
                {
                    return null;
                }

                throw;
            }
        }

        return await Poll(Probe, r => r is not null, timeoutS: 40, intervalS: 2, what: "the new session's credentials are accepted");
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
            var code = e.ErrorCode;
            // A just-issued caller session can also be refused as an unknown token while it propagates.
            if (code == "AccessDenied" || code == "InvalidClientTokenId")
            {
                return null;
            }

            throw;
        }
    }

    /// <summary>
    /// True once the call succeeds; False while the session's new policy or its new access key is still
    /// propagating to S3.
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
            var code = e.ErrorCode;

            if (code == "AccessDenied" || code == "InvalidAccessKeyId")
            {
                return false;
            }

            throw;
        }
    }

    /// <summary>
    /// (code, message, HTTP status) once AssumeRole is refused; _SUCCEEDED while it succeeds.
    /// </summary>
    private static async Task<(string, string, int)?> AssumeOutcome(AmazonSecurityTokenServiceClient sts, string roleArn, string session, int durationS)
    {
        try
        {
            await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = session, DurationSeconds = durationS });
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
