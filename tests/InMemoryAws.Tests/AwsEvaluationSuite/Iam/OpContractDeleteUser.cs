// Translated from behavioral/iam/check_op_contract_delete_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-deleteUser</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDeleteUser
{
    /// <summary>
    /// DeleteUser removes an unencumbered user; DeleteConflict while an access key remains, the user
    /// survives that conflict, and the identical call succeeds once the key is removed.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-deleteUser")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        // success path
        var userName = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        var resp = await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
        Ensure((int)resp.HttpStatusCode == 200, "resp['ResponseMetadata']['HTTPStatusCode'] == 200");
        var (code, codeMsg) = await ClientError(() => iam.GetUserAsync(new GetUserRequest { UserName = userName }));
        Ensure(code == "NoSuchEntity", $"expected user gone, got {code}");
        Ensure(codeMsg == $"The user with name {userName} cannot be found.", $"unexpected error message {Py.Repr(codeMsg)}");

        // error boundary: user still has an access key -> DeleteConflictException
        var conflictUser = FidelityContext.UniqueName("sim2real-behav-user-conflict-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = conflictUser });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = conflictUser }), "NoSuchEntity"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = conflictUser })).AccessKey;
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = conflictUser, AccessKeyId = key.AccessKeyId }),
            "NoSuchEntity"));

        var (conflictCode, conflictCodeMsg) = await ClientError(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = conflictUser }));
        Ensure(conflictCode == "DeleteConflict", $"expected DeleteConflict, got {conflictCode}");
        Ensure(conflictCodeMsg == "Cannot delete entity, must delete access keys first.", $"unexpected error message {Py.Repr(conflictCodeMsg)}");

        // effect-absent: the rejected delete did not go through
        var survives = (await iam.GetUserAsync(new GetUserRequest { UserName = conflictUser })).User.UserName;
        Ensure(survives == conflictUser, $"user should survive a DeleteConflict, got {Py.Repr(survives)}");

        // restore: remove the blocking key, then the identical call must now succeed
        await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = conflictUser, AccessKeyId = key.AccessKeyId });
        var resp2 = await iam.DeleteUserAsync(new DeleteUserRequest { UserName = conflictUser });
        Ensure((int)resp2.HttpStatusCode == 200, "resp2['ResponseMetadata']['HTTPStatusCode'] == 200");
        var (code2, code2Msg) = await ClientError(() => iam.GetUserAsync(new GetUserRequest { UserName = conflictUser }));
        Ensure(code2 == "NoSuchEntity", $"expected user gone after restore, got {code2}");
        Ensure(code2Msg == $"The user with name {conflictUser} cannot be found.", $"unexpected error message {Py.Repr(code2Msg)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
