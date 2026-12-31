// Translated from behavioral/sts/check_chained_session_carries_the_second_role_identity_and_its_deletion_refuses_the_first_session.py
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
using S3Tag = Amazon.S3.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.chained-session-carries-the-second-role-identity-and-its-deletion-refuses-the-first-session</summary>
[Category("AwsEvaluationSuite")]
public sealed class ChainedSessionCarriesTheSecondRoleIdentityAndItsDeletionRefusesTheFirstSession
{
    private const string Check = "chained-session-carries-the-second-role-identity-and-its-deletion-refuses-the-first-session";

    private const int DurationS = 1200;
    private const int ExpirySlackS = 120;
    private static readonly byte[] Body = Encoding.ASCII.GetBytes(Repeat("chained-session-object\n", 77));
    // : What an error probe answers while the call still succeeds.
    private static readonly (string, string, int)? Succeeded = ("succeeded", "the call succeeded", 200);

    /// <summary>
    /// A session of one role assumes a second role: the chained credentials resolve to the second role's
    /// session and sign S3 work the base principal reads back; deleting the second role makes the first
    /// session's AssumeRole refuse with AccessDenied naming that session as the caller.
    /// </summary>
    [Test]
    [DisplayName("sts.chained-session-carries-the-second-role-identity-and-its-deletion-refuses-the-first-session")]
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
        var bucket = FidelityContext.UniqueName("sim2real-behav-chain-");

        var first = FidelityContext.UniqueName("sim2real-behav-first-");
        var second = FidelityContext.UniqueName("sim2real-behav-second-");
        var firstArn = $"arn:{partition}:iam::{account}:role/{first}";
        var secondArn = $"arn:{partition}:iam::{account}:role/{second}";
        // Both roles trust the account; the first role's identity policy is what lets its session chain.
        var accountRoot = new Dictionary<string, string> { ["AWS"] = $"arn:{partition}:iam::{account}:root" };
        var firstId = await CreateRole(ctx, iam, first, ToJson(accountRoot));
        await PutPolicy(ctx, iam, first, new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:AssumeRole", ["Resource"] = secondArn });
        var secondId = await CreateRole(ctx, iam, second, ToJson(accountRoot));
        await PutPolicy(
            ctx,
            iam,
            second,
            new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = new JsonArray("s3:CreateBucket", "s3:PutObject"),
                ["Resource"] = new JsonArray($"arn:{partition}:s3:::{bucket}", $"arn:{partition}:s3:::{bucket}/*"),
            });

        var firstSession = FidelityContext.UniqueName("hop1-");
        var hop1 = await Poll(
            () => TryAssume(sts, new AssumeRoleRequest { RoleArn = firstArn, RoleSessionName = firstSession }),
            r => r is not null,
            timeoutS: 40,
            intervalS: 3,
            what: "the first role becomes assumable");
        var firstSts = ctx.StsClient(credentials: hop1!.Credentials);
        var firstSessionArn = $"arn:{partition}:sts::{account}:assumed-role/{first}/{firstSession}";
        Ensure(hop1!.AssumedRoleUser.Arn == firstSessionArn, $"first hop Arn {Py.Repr(hop1!.AssumedRoleUser.Arn)}");

        var secondSession = FidelityContext.UniqueName("hop2-");
        var hop2 = await Poll(
            () => TryAssume(firstSts, new AssumeRoleRequest { RoleArn = secondArn, RoleSessionName = secondSession, DurationSeconds = DurationS }),
            r => r is not null,
            timeoutS: 40,
            intervalS: 3,
            what: "the first session can assume the second role");
        AssertExpiration(hop2!.Credentials, DurationS);
        var secondSessionArn = $"arn:{partition}:sts::{account}:assumed-role/{second}/{secondSession}";
        var expectedUser = new AssumedRoleUser { Arn = secondSessionArn, AssumedRoleId = $"{secondId}:{secondSession}" };
        Ensure(
            Py.Equal(hop2!.AssumedRoleUser, expectedUser),
            $"chained AssumedRoleUser {Py.Repr(hop2!.AssumedRoleUser)}, expected {Py.Repr(expectedUser)}");

        var secondSts = ctx.StsClient(credentials: hop2!.Credentials);
        var secondS3 = ctx.S3Client(credentials: hop2!.Credentials);
        var ident = await FirstIdentity(secondSts);
        Ensure(
            (ident!.Arn, ident!.UserId, ident!.Account) == (secondSessionArn, $"{secondId}:{secondSession}", account),
            $"chained session GetCallerIdentity {Py.Repr(ident)}");
        var stillFirst = await FirstIdentity(firstSts);
        Ensure(
            (stillFirst!.Arn, stillFirst!.UserId) == (firstSessionArn, $"{firstId}:{firstSession}"),
            $"the first session resolves to {Py.Repr(stillFirst)} after chaining");

        var createKwargs = new PutBucketRequest { BucketName = bucket };
        // us-east-1 is the S3 region that refuses an explicit LocationConstraint.
        if (ctx.Region != "us-east-1")
        {
            createKwargs.BucketRegionName = ctx.Region;
        }

        await Poll(
            () => TryS3(() => secondS3.PutBucketAsync(createKwargs)),
            ok => ok == true,
            timeoutS: 40,
            intervalS: 3,
            what: "the chained session can create its bucket");
        ctx.OnCleanup(() => DeleteBucketIfExists(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new S3Tag { Key = "sim2real", Value = Check }] });
        await secondS3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "chained.txt", InputStream = new MemoryStream(Body) });
        var got = await S3Fidelity.GetBytes(s3, bucket, "chained.txt");
        Ensure(Py.Equal(got, Body), $"the chained session's object reads back {got.Length} bytes, expected {Body.Length}");
        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = "chained.txt" });
        await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });

        await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = second, PolicyName = "sim2real-inline" });
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = second });
        var (code, message, status) = (await Poll(
            () => AssumeOutcome(firstSts, secondArn, FidelityContext.UniqueName("hop2b-")),
            r => r != Succeeded,
            timeoutS: 35,
            intervalS: 2,
            what: "the first session's AssumeRole on the deleted role is refused"))!.Value;
        var denied = ("AccessDenied", $"User: {firstSessionArn} is not authorized to perform: sts:AssumeRole on resource: {secondArn}");
        Ensure(denied == (code, message), $"chained AssumeRole on a deleted role answered {Py.Repr((code, message))}, expected {Py.Repr(denied)}");
        Ensure(400 <= status && status < 500, $"refusal was HTTP {Py.Repr(status)}, not 4xx");
        var after = await secondSts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(after.Arn == secondSessionArn, $"the issued chained session resolves to {Py.Repr(after.Arn)}");
    }

    private static async Task<string> CreateRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string name, JsonNode? principal)
    {
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = principal?.DeepClone(),
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleId = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.RoleId;
        ctx.OnCleanup(() => DeleteRoleIfExists(iam, name));
        return roleId;
    }

    private static async Task PutPolicy(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string role, JsonNode? statement)
    {
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = role,
            PolicyName = "sim2real-inline",
            PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)statement?.DeepClone()) }),
        });
        ctx.OnCleanup(() => DeleteRolePolicyIfExists(iam, role, "sim2real-inline"));
    }

    private static void AssertExpiration(Credentials creds, double durationS)
    {
        Ensure(
            !string.IsNullOrEmpty(creds.AccessKeyId) && !string.IsNullOrEmpty(creds.SecretAccessKey) && !string.IsNullOrEmpty(creds.SessionToken),
            "the chained AssumeRole returned incomplete credentials");
        var expiration = At(creds.Expiration);
        var remaining = (expiration - FidelityTime.UtcNow).TotalSeconds;
        Ensure(
            Math.Abs(remaining - durationS) <= ExpirySlackS,
            $"chained Expiration is {remaining:F0}s from now, expected {durationS}s +/- {ExpirySlackS}s");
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
