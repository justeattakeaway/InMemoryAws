// Translated from behavioral/iam/check_create_access_key_quota_exceeded_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.create-access-key-quota-exceeded-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateAccessKeyQuotaExceededRejected
{
    /// <summary>
    /// A third CreateAccessKey for a user with 2 keys fails with LimitExceeded and the exact quota message
    /// and leaves the two keys; after one is deleted the same call issues a new key.
    /// </summary>
    [Test]
    [DisplayName("iam.create-access-key-quota-exceeded-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-akquota-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }), "NoSuchEntity"));

        List<string> keyIds = [];

        foreach (var _ in Enumerable.Range(0, 2))
        {
            var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
            keyIds.Add(key.AccessKeyId);
        }

        foreach (var kid in keyIds)
        {
            ctx.OnCleanup(() => Ignore(
                () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = kid }),
                "NoSuchEntity"));
        }

        var listed = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []);
        Ensure(listed.Count == 2, $"expected exactly 2 access keys after the positive control, got {listed.Count}");

        var (code, codeMsg) = await ClientError(() => iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName }));
        Ensure(code == "LimitExceeded", $"expected LimitExceeded for a 3rd access key, got {Py.Repr(code)}");
        Ensure(codeMsg == "Cannot exceed quota for AccessKeysPerUser: 2", $"unexpected error message {Py.Repr(codeMsg)}");

        // the rejected call must not have created a third key
        var listedAfter = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []);
        Ensure(listedAfter.Count == 2, $"expected quota still pinned at 2 after the rejected call, got {listedAfter.Count}");
        Ensure(
            (listedAfter.Select(k => k.AccessKeyId).ToHashSet()).SetEquals(keyIds.ToHashSet()),
            $"expected the persisted key set unchanged at {Py.Repr(keyIds.Order(StringComparer.Ordinal).ToList())}, got {Py.Repr((listedAfter.Select(k => k.AccessKeyId)).Order(StringComparer.Ordinal).ToList())}");

        // restore: freeing one slot must let the identical call succeed again
        var freedKid = keyIds[0];
        await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = freedKid });
        var newKey = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var newKid = newKey.AccessKeyId;
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = newKid }),
            "NoSuchEntity"));
        Ensure(newKid != freedKid, "expected a freshly-issued access key id, not a reused one");
        var listedFinal = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []);
        var finalIds = listedFinal.Select(k => k.AccessKeyId).ToHashSet();
        Ensure(
            finalIds.SetEquals([keyIds[1], newKid]),
            $"expected exactly the surviving original key and the new one, got {Py.Repr(finalIds.Order(StringComparer.Ordinal).ToList())}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
