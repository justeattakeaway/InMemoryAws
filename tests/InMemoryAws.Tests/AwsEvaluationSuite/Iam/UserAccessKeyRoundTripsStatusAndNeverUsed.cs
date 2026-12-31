// Translated from behavioral/iam/check_user_access_key_round_trips_status_and_never_used.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.user-access-key-round-trips-status-and-never-used</summary>
[Category("AwsEvaluationSuite")]
public sealed class UserAccessKeyRoundTripsStatusAndNeverUsed
{
    /// <summary>
    /// A new access key is Active with a 40-char secret and listed alone; GetAccessKeyLastUsed reports it
    /// never used (no LastUsedDate, ServiceName/Region "N/A"), and Inactive round-trips through
    /// ListAccessKeys.
    /// </summary>
    [Test]
    [DisplayName("iam.user-access-key-round-trips-status-and-never-used")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var (user, _) = await MintUser(ctx, iam, "sim2real-bap-dev-");
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        ctx.OnCleanup(() => DropKey(iam, user, key.AccessKeyId));
        Ensure(
            (key.UserName, key.Status.Value, key.SecretAccessKey.Length) == (user, "Active", 40),
            $"CreateAccessKey returned user={Py.Repr(key.UserName)} status={Py.Repr(key.Status.Value)} secret length {key.SecretAccessKey.Length}");
        Ensure(key.AccessKeyId.StartsWith("AKIA", StringComparison.Ordinal), $"a long-term key id starts AKIA: {Py.Repr(key.AccessKeyId)}");

        var listed = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })).AccessKeyMetadata ?? []);
        Ensure(
            (listed.Select(k => (k.AccessKeyId, k.Status.Value, k.UserName)).ToList()).SequenceEqual([(key.AccessKeyId, "Active", user)]),
            $"ListAccessKeys returned {Py.Repr(listed)}");

        var last = await iam.GetAccessKeyLastUsedAsync(new GetAccessKeyLastUsedRequest { AccessKeyId = key.AccessKeyId });
        var used = last.AccessKeyLastUsed;
        Ensure(last.UserName == user, $"GetAccessKeyLastUsed names {Py.Repr(last.UserName)}");
        Ensure(used.LastUsedDate is null, $"a never-used key has no LastUsedDate; got {Py.Repr(used)}");
        Ensure((used.ServiceName, used.Region) == ("N/A", "N/A"), $"a never-used key reports ServiceName/Region N/A; got {Py.Repr(used)}");

        await iam.UpdateAccessKeyAsync(new UpdateAccessKeyRequest { UserName = user, AccessKeyId = key.AccessKeyId, Status = "Inactive" });
        var after = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })).AccessKeyMetadata ?? []);
        Ensure((after.Select(k => k.Status.Value).ToList()).SequenceEqual(["Inactive"]), $"the status change did not persist: {Py.Repr(after)}");
    }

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
                throw new FidelityAssertionException($"iam user {name}: {exc.Message}", exc);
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
                throw new FidelityAssertionException($"access key {keyId}: {exc.Message}", exc);
            }
        }
    }
}
