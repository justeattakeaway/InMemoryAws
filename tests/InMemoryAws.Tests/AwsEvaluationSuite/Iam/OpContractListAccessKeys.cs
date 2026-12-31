// Translated from behavioral/iam/check_op_contract_list_access_keys.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-listAccessKeys</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListAccessKeys
{
    private const string Check = "op-contract-listAccessKeys";

    /// <summary>
    /// ListAccessKeys reflects exactly the access keys created for the user, each reported Active with the
    /// correct UserName; listing keys for a UserName that doesn't exist yields NoSuchEntityException.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-listAccessKeys")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-listkeys-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var initial = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []);
        Ensure(Py.Equal(initial, Array.Empty<object>()), $"expected no access keys for a fresh user, got {Py.Repr(initial)}");

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = keyId }));
        Ensure(key.Status.Value == "Active", $"expected Active, got {key.Status.Value}");

        var listed = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = userName })).AccessKeyMetadata ?? []);
        Ensure(listed.Count == 1, $"expected exactly 1 access key, got {Py.Repr(listed)}");
        Ensure(listed[0].AccessKeyId == keyId, $"expected {keyId}, got {listed[0].AccessKeyId}");
        Ensure(listed[0].UserName == userName, $"expected {userName}, got {listed[0].UserName}");
        Ensure(listed[0].Status.Value == "Active", $"expected Active, got {listed[0].Status.Value}");
        Ensure(listed[0].CreateDate is not null, $"CreateDate missing from AccessKeyMetadata: {Py.Repr(listed[0])}");

        var missingUser = FidelityContext.UniqueName("sim2real-listkeys-missing-");
        var (code, message) = await Error(() => iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = missingUser }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The user with name {missingUser} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call succeeded and returned {Py.Repr(result)}");
}
