// Translated from behavioral/iam/check_delete_user_with_only_an_inactive_access_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-user-with-only-an-inactive-access-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteUserWithOnlyAnInactiveAccessKeyRejected
{
    private const string Check = "delete-user-with-only-an-inactive-access-key-rejected";

    private const string HasKeys = "Cannot delete entity, must delete access keys first.";

    /// <summary>
    /// Deactivating a user's only access key does not unblock DeleteUser: it stays DeleteConflict until the
    /// key is deleted, so an access review that only disables keys cannot remove the user.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-user-with-only-an-inactive-access-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-inactkey-");
        var uid = (await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Tags = [new Tag { Key = "sim2real", Value = Check }] })).User.UserId;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }), "NoSuchEntity"));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey.AccessKeyId;
        ctx.OnCleanup(Teardown(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = key }), "NoSuchEntity"));

        await iam.UpdateAccessKeyAsync(new UpdateAccessKeyRequest { UserName = user, AccessKeyId = key, Status = "Inactive" });
        var keys = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })).AccessKeyMetadata ?? []).Select(k => (k.AccessKeyId == key, k.Status.Value)).ToList();
        Ensure(keys.SequenceEqual([(true, "Inactive")]), $"the user's one key must read Inactive; got {Py.Repr(keys)}");

        var got = await Error(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        Ensure(
            got == ("DeleteConflict", HasKeys),
            $"DeleteUser with only an Inactive key: expected ('DeleteConflict', {Py.Repr(HasKeys)}), got {Py.Repr(got)}");
        Ensure((await iam.GetUserAsync(new GetUserRequest { UserName = user })).User.UserId == uid, "the refused delete changed the user");
        keys = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })).AccessKeyMetadata ?? []).Select(k => (k.AccessKeyId == key, k.Status.Value)).ToList();
        Ensure(keys.SequenceEqual([(true, "Inactive")]), $"the refused delete must leave the key Inactive; got {Py.Repr(keys)}");

        await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = key });
        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = user });
        var gone = ("NoSuchEntity", $"The user with name {user} cannot be found.");
        got = await Error(() => iam.GetUserAsync(new GetUserRequest { UserName = user }));
        Ensure(got == gone, $"once the key is deleted the delete must take: expected {Py.Repr(gone)}, got {Py.Repr(got)}");
        got = await Error(() => iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user }));
        Ensure(got == gone, $"the deleted user must refuse a new key: expected {Py.Repr(gone)}, got {Py.Repr(got)}");
    }

    /// <summary>
    /// (code, message) of a call real AWS refuses; an unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call succeeded: {Py.Repr(result)}");
}
