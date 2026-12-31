// Translated from behavioral/sts/check_get_federation_token_no_policy_grants_no_permissions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-federation-token-no-policy-grants-no-permissions</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetFederationTokenNoPolicyGrantsNoPermissions
{
    private const string ManagedTagKey = "sim2real:managed";

    // : What ``_error`` returns for a call that succeeds: a code no AWS error can carry.
    private static readonly (string, string?)? Succeeded = ("<call succeeded>", null);

    /// <summary>
    /// A federation token minted without Policy/PolicyArns has no permissions even for an allow-all caller:
    /// ListBuckets fails AccessDenied with the exact no-session-policy message, while a token whose Policy
    /// allows s3:ListAllMyBuckets can list (positive control).
    /// </summary>
    [Test]
    [DisplayName("sts.get-federation-token-no-policy-grants-no-permissions")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: a federated session with no session policy may still list buckets")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var (userName, userArn, userCreds) = await CreateUser(ctx, iam, AllowAllPolicy());
        var client = ctx.StsClient(credentials: userCreds);

        var positiveFedName = "fed-" + Py.Head(Guid.NewGuid().ToString("N"), 10);
        var positiveResp = await client.GetFederationTokenAsync(new GetFederationTokenRequest
        {
            Name = positiveFedName,
            Policy = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
            }),
        });
        var positiveCreds = positiveResp.Credentials;
        await WaitForCreds(ctx, positiveCreds);
        var positiveS3 = ctx.S3Client(credentials: positiveCreds);
        var positive = await StableError(() => positiveS3.ListBucketsAsync(new ListBucketsRequest()), ["InvalidClientTokenId", "InvalidAccessKeyId"]);
        Ensure(
            positive == Succeeded,
            $"positive control failed: a federation token whose Policy explicitly allows s3:ListAllMyBuckets must be able to make that call; got {Py.Repr(positive)}");

        var fedName = "fed-" + Py.Head(Guid.NewGuid().ToString("N"), 10);
        var resp = await client.GetFederationTokenAsync(new GetFederationTokenRequest { Name = fedName });
        var creds = resp.Credentials;
        await WaitForCreds(ctx, creds);

        var scopedS3 = ctx.S3Client(credentials: creds);
        var (code, message) = (await StableError(
            () => scopedS3.ListBucketsAsync(new ListBucketsRequest()),
            ["InvalidClientTokenId", "InvalidAccessKeyId"]))!.Value;
        Ensure(code == "AccessDenied", $"a federated session with no session policy must have no permissions at all, got code={Py.Repr(code)}");
        Ensure(
            message == $"User: arn:aws:sts::{account}:federated-user/{fedName} is not authorized to perform: s3:ListAllMyBuckets because no session policy allows the s3:ListAllMyBuckets action",
            message ?? "");
    }

    /// <summary>
    /// fn()'s error (code, message), or `_SUCCEEDED` when the call succeeds.
    /// </summary>
    private static async Task<(string, string?)?> Error(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode, err.Message);
        }

        return Succeeded;
    }

    private static async Task<T> PollUntil<T, T2>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, T2 description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T last = default!;

        while (true)
        {
            last = await probe();

            if (predicate(last))
            {
                return last;
            }

            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{Py.Str(description)} not reached within {timeoutS}s; last observed: {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>
    /// Block until new credentials authenticate; they are eventually consistent and can fail with
    /// InvalidClientTokenId / SignatureDoesNotMatch until they propagate.
    /// </summary>
    private static async Task<Credentials> WaitForCreds(FidelityContext ctx, Credentials creds)
    {
        var probeClient = ctx.StsClient(credentials: creds);

        async Task<bool?> Probe()
        {
            try
            {
                await probeClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        await PollUntil(Probe, ok => ok == true, timeoutS: 60, intervalS: 2, description: "new access key becomes usable");
        return creds;
    }

    /// <summary>
    /// `_error(fn)` retried past credential-propagation transients; new session tokens can flap between
    /// accepted and InvalidClientTokenId for about a minute. May return _SUCCEEDED.
    /// </summary>
    private static async Task<(string, string?)?> StableError<T>(Func<Task<T>> fn, List<string>? transient = null, double timeoutS = 150)
    {
        transient ??= ["InvalidClientTokenId"];
        var transientSet = transient.ToHashSet();
        return await PollUntil(
            () => Error(fn),
            err => !transientSet.Contains(err!.Value.Item1),
            timeoutS,
            intervalS: 4,
            description: "error code stabilises past credential propagation");
    }

    /// <summary>
    /// Full IAM user teardown: keys and inline policies must go before the user itself.
    /// </summary>
    private static async Task DeleteUser(AmazonIdentityManagementServiceClient iam, string name)
    {
        foreach (var key in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = name })).AccessKeyMetadata ?? []))
        {
            try
            {
                await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = name, AccessKeyId = key.AccessKeyId });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        foreach (var policy in ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = name })).PolicyNames ?? []))
        {
            try
            {
                await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = name, PolicyName = policy });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }
        }

        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = name });
    }

    /// <summary>
    /// Create an IAM user + access key, confirmed usable. Returns (user_name, user_arn, creds).
    /// </summary>
    private static async Task<(string, string, Credentials)> CreateUser(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, JsonNode? permissionsPolicy = null)
    {
        var name = FidelityContext.UniqueName("sim2real-behav-sts-user-");
        var resp = await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Tags = [new IamTag { Key = ManagedTagKey, Value = "true" }] });
        ctx.OnCleanup(() => DeleteUser(iam, name));
        var arn = resp.User.Arn;

        if (permissionsPolicy is not null)
        {
            await iam.PutUserPolicyAsync(new PutUserPolicyRequest
            {
                UserName = name,
                PolicyName = "perm",
                PolicyDocument = Dumps(permissionsPolicy),
            });
        }

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name })).AccessKey;
        var creds = new Credentials { AccessKeyId = key.AccessKeyId, SecretAccessKey = key.SecretAccessKey };
        await WaitForCreds(ctx, creds);
        return (name, arn, creds);
    }

    private static JsonNode? AllowAllPolicy()
    {
        return new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "*", ["Resource"] = "*" }),
        };
    }
}
