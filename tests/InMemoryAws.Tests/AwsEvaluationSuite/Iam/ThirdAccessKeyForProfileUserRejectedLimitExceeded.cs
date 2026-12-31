// Translated from behavioral/iam/check_third_access_key_for_profile_user_rejected_limit_exceeded.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.third-access-key-for-profile-user-rejected-limit-exceeded</summary>
[Category("AwsEvaluationSuite")]
public sealed class ThirdAccessKeyForProfileUserRejectedLimitExceeded
{
    private const string QuotaMessage = "Cannot exceed quota for AccessKeysPerUser: 2";

    /// <summary>
    /// The 2-key quota counts a key regardless of status: deactivating one of a user's two keys frees no
    /// slot, so a third CreateAccessKey is still refused with exactly LimitExceeded and the persisted set
    /// -- statuses included -- is unchanged.
    /// </summary>
    [Test]
    [DisplayName("iam.third-access-key-for-profile-user-rejected-limit-exceeded")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var (user, _) = await MintUser(ctx, iam, "sim2real-bap-stg-");
        List<string> ids = [];

        foreach (var _ in Enumerable.Range(0, 2))
        {
            var k = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
            ctx.OnCleanup(() => DropKey(iam, user, k.AccessKeyId));
            ids.Add(k.AccessKeyId);
        }

        Ensure(ids.ToHashSet().Count == 2, $"two CreateAccessKey calls must mint two distinct keys; got {Py.Repr(ids)}");

        var (deactivated, untouched) = (ids[0], ids[1]);
        await iam.UpdateAccessKeyAsync(new UpdateAccessKeyRequest { UserName = user, AccessKeyId = deactivated, Status = "Inactive" });

        var (code, message) = await Error(() => iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user }));
        Ensure(
            code == "LimitExceeded",
            $"a third access key must be refused with exactly LimitExceeded even with one key deactivated; got {Py.Repr(code)}");
        Ensure(message == QuotaMessage, $"a third access key's refusal message must be exact; got {Py.Repr(message)}");

        var listed = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })).AccessKeyMetadata ?? []);
        Ensure(
            (listed.Select(k => k.AccessKeyId)).Order(StringComparer.Ordinal).ToList().SequenceEqual(ids.Order(StringComparer.Ordinal).ToList()),
            $"the refused create must add nothing; ListAccessKeys {Py.Repr((listed.Select(k => k.AccessKeyId)).Order(StringComparer.Ordinal).ToList())}");
        var statuses = listed.ToDictionary(k => k.AccessKeyId, k => k.Status.Value);
        Ensure(
            statuses[deactivated] == "Inactive",
            $"the refused create must not reactivate the deactivated key; got {Py.Repr(statuses[deactivated])}");
        Ensure(statuses[untouched] == "Active", $"the untouched key must stay Active; got {Py.Repr(statuses[untouched])}");
    }

    /// <summary>
    /// Call fn(); return the (Error.Code, Error.Message) of the ClientError it must raise.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// Create one IAM user and register its teardown immediately. Returns (name, arn).
    /// </summary>
    private static async Task<(string, string)> MintUser(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        var arn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name })).User.Arn;
        ctx.OnCleanup(() => DropUser(iam, name));
        return (name, arn);
    }

    /// <summary>
    /// Teardown: everything that makes DeleteUser raise DeleteConflict goes first.
    /// </summary>
    private static async Task DropUser(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            foreach (var k in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = name })).AccessKeyMetadata ?? []))
            {
                await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = name, AccessKeyId = k.AccessKeyId });
            }

            foreach (var p in ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = name })).PolicyNames ?? []))
            {
                await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = name, PolicyName = p });
            }

            foreach (var p in ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = name })).AttachedPolicies ?? []))
            {
                await iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = name, PolicyArn = p.PolicyArn });
            }

            foreach (var g in ((await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = name })).Groups ?? []))
            {
                await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = g.GroupName, UserName = name });
            }

            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = name });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    private static async Task DropKey(AmazonIdentityManagementServiceClient iam, string user, string keyId)
    {
        try
        {
            await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = keyId });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }
}
