// Translated from behavioral/sts/check_get_caller_identity_reflects_iam_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-caller-identity-reflects-iam-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetCallerIdentityReflectsIamUser
{
    // The tag the suite stamps on every resource it creates, so a leftover can be found by
    // leftovers.
    private const string ManagedTagKey = "sim2real:managed";

    /// <summary>
    /// GetCallerIdentity returns the exact Arn/Account/UserId of the IAM user whose credentials signed the
    /// request.
    /// </summary>
    [Test]
    [DisplayName("sts.get-caller-identity-reflects-iam-user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sts = ctx.Sts;
        var iam = ctx.Iam;
        var account = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var (userName, userArn, userCreds) = await CreateUser(ctx, iam);
        var userId = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User.UserId;

        var client = ctx.StsClient(credentials: SigningCredentials(userCreds!));
        var identity = await client.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(identity.Arn == userArn, Py.Repr(identity));
        Ensure(identity.Account == account, Py.Repr(identity));
        Ensure(identity.UserId == userId, Py.Repr(identity));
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
    /// Block until freshly-minted credentials are usable. A brand new access key is not immediately valid
    /// everywhere; the first signed call can fail with InvalidClientTokenId / SignatureDoesNotMatch until
    /// it propagates. Poll GetCallerIdentity (which every principal may call) until it succeeds so checks
    /// never flake on propagation.
    /// </summary>
    private static async Task<JsonNode?> WaitForCreds(FidelityContext ctx, JsonNode? creds)
    {
        var probeClient = ctx.StsClient(credentials: SigningCredentials(creds!));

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
    /// Create an IAM user + access key. Returns (user_name, user_arn, creds). The returned credentials are
    /// already confirmed usable (see `_wait_for_creds`) so callers never race key propagation.
    /// </summary>
    private static async Task<(string, string, JsonNode?)> CreateUser(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, JsonNode? permissionsPolicy = null)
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
        JsonNode? creds = new JsonObject { ["AccessKeyId"] = key.AccessKeyId, ["SecretAccessKey"] = key.SecretAccessKey };
        await WaitForCreds(ctx, creds?.DeepClone());
        return (name, arn, creds);
    }
}
