// Translated from behavioral/iam/check_op_contract_create_access_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-create-access-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractCreateAccessKey
{
    /// <summary>
    /// CreateAccessKey returns Active keys for the user; a third fails with LimitExceeded and its exact
    /// message, leaving the two listed keys, and after one is deleted the same call issues a new Active
    /// key.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-create-access-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var userName = FidelityContext.UniqueName("sim2real-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => DeleteUserWithKeys(iam, userName));

        var key1 = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        Ensure(key1.UserName == userName, $"expected UserName {Py.Repr(userName)}, got {Py.Repr(key1.UserName)}");
        Ensure(key1.Status.Value == "Active", $"expected new access key Active, got {Py.Repr(key1.Status.Value)}");
        Ensure(
            !string.IsNullOrEmpty(key1.AccessKeyId) && !string.IsNullOrEmpty(key1.SecretAccessKey),
            $"expected non-empty AccessKeyId/SecretAccessKey, got {Py.Repr(key1)}");

        var key2 = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        Ensure(key2.AccessKeyId != key1.AccessKeyId, $"expected a distinct AccessKeyId for the second key, got {Py.Repr(key2.AccessKeyId)} twice");

        // break: at the 2-key cap, a third create is rejected
        var (code, message) = await Error(() => iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName }));
        Ensure(code == "LimitExceeded", $"expected LimitExceeded (max 2 access keys/user), got {code}");
        var expected = "Cannot exceed quota for AccessKeysPerUser: 2";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // effect-absent: the rejected create must not have persisted a third key
        var listedIds = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []).Select(k => k.AccessKeyId).ToHashSet();
        Ensure(
            listedIds.SetEquals([key1.AccessKeyId, key2.AccessKeyId]),
            $"expected exactly the two created keys after the rejected create, got {Py.Repr(listedIds.Order(StringComparer.Ordinal).ToList())}");

        // restore: free a slot, then the identical call must now succeed
        await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = key1.AccessKeyId });
        var key3 = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        Ensure(
            !new[] { key1.AccessKeyId, key2.AccessKeyId }.Contains(key3.AccessKeyId),
            $"expected a fresh AccessKeyId after restoring a slot, got {Py.Repr(key3.AccessKeyId)}");
        Ensure(key3.Status.Value == "Active", $"expected restored access key Active, got {Py.Repr(key3.Status.Value)}");

        var listedAfter = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []).Select(k => k.AccessKeyId).ToHashSet();
        Ensure(
            listedAfter.SetEquals([key2.AccessKeyId, key3.AccessKeyId]),
            $"expected exactly the surviving and restored keys, got {Py.Repr(listedAfter.Order(StringComparer.Ordinal).ToList())}");
    }

    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");

    private static async Task DeleteUserWithKeys(AmazonIdentityManagementServiceClient iam, string userName)
    {
        foreach (var k in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []))
        {
            await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = k.AccessKeyId });
        }

        try
        {
            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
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
