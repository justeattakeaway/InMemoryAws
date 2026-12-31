// Translated from behavioral/iam/check_op_contract_delete_access_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-deleteAccessKey</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDeleteAccessKey
{
    /// <summary>
    /// DeleteAccessKey removes the key (idempotent read reflects it); NoSuchEntity on unknown id.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-deleteAccessKey")]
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

        // success path: delete the key and confirm it disappears from ListAccessKeys
        var resp = await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId });
        var status = (int)resp.HttpStatusCode;
        Ensure(status == 200, $"expected 200 from DeleteAccessKey, got {status}");
        var remaining = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []).Select(k => k.AccessKeyId).ToList();
        Ensure(!remaining.Contains(keyId), "deleted access key still listed");

        // error boundary: deleting the same (now-nonexistent) key again -> NoSuchEntityException
        var (code, message) = await Error(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The Access Key with id {keyId} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // distinct boundary: a well-formed but never-issued AccessKeyId also 404s
        var (code2, message2) = await Error(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest
        {
            UserName = userName,
            AccessKeyId = "AKIAZZZZZZZZZZZZZZZZ",
        }));
        Ensure(code2 == "NoSuchEntity", $"expected NoSuchEntity, got {code2}");
        var expected2 = "The Access Key with id AKIAZZZZZZZZZZZZZZZZ cannot be found.";
        Ensure(message2 == expected2, $"expected message {Py.Repr(expected2)}, got {Py.Repr(message2)}");
    }

    /// <summary>
    /// Call fn(); return its (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded and returned {Py.Repr(result)}");
}
