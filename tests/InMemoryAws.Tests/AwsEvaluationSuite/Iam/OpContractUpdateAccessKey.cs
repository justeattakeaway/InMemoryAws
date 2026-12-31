// Translated from behavioral/iam/check_op_contract_update_access_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-updateAccessKey</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractUpdateAccessKey
{
    /// <summary>
    /// UpdateAccessKey: Active&lt;-&gt;Inactive status toggle is durable, and a well-formed-but-nonexistent
    /// AccessKeyId is rejected with NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-updateAccessKey")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-uak-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId }));
        Ensure(key.Status.Value == "Active", "key['Status'] == 'Active'");

        // Success path: Active -> Inactive
        await iam.UpdateAccessKeyAsync(new UpdateAccessKeyRequest { UserName = userName, AccessKeyId = keyId, Status = "Inactive" });
        var status = await KeyStatus(iam, userName, keyId);
        Ensure(status == "Inactive", $"expected Inactive after update, got {status}");

        // Success path: Inactive -> Active (round trip)
        await iam.UpdateAccessKeyAsync(new UpdateAccessKeyRequest { UserName = userName, AccessKeyId = keyId, Status = "Active" });
        status = await KeyStatus(iam, userName, keyId);
        Ensure(status == "Active", $"expected Active after round-trip update, got {status}");

        // Error boundary: well-formed but nonexistent AccessKeyId -> NoSuchEntityException
        var bogusKeyId = "AKIA" + (new string('0', 16));
        var (code, message) = await Error(() => iam.UpdateAccessKeyAsync(new UpdateAccessKeyRequest
        {
            UserName = userName,
            AccessKeyId = bogusKeyId,
            Status = "Inactive",
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for bogus AccessKeyId, got {code}");
        var expected = $"The Access Key with id {bogusKeyId} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // Effect-absent: the rejected call must not have touched the real key's state.
        status = await KeyStatus(iam, userName, keyId);
        Ensure(status == "Active", $"real key status must be unaffected by rejected update, got {status}");
    }

    private static async Task<string> KeyStatus(AmazonIdentityManagementServiceClient iam, string userName, string keyId)
    {
        var metas = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []);

        foreach (var m in metas)
        {
            if (m.AccessKeyId == keyId)
            {
                return m.Status.Value;
            }
        }

        throw Fail($"access key {keyId} not found in ListAccessKeys");
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
