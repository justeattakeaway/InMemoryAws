// Translated from behavioral/iam/check_iam_access_key_crud.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.iam-access-key-crud</summary>
[Category("AwsEvaluationSuite")]
public sealed class IamAccessKeyCrud
{
    private const string Check = "iam-access-key-crud";

    /// <summary>
    /// CreateAccessKey -&gt; ListAccessKeys shows it (AKIA prefix) -&gt; DeleteAccessKey -&gt; gone,
    /// unusable via an independent read, and unmutable.
    /// </summary>
    [Test]
    [DisplayName("iam.iam-access-key-crud")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/", Tags = [new IamTag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));

        var resp = await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user });
        var key = resp.AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = keyId }),
            "NoSuchEntity"));

        Ensure(keyId.StartsWith("AKIA", StringComparison.Ordinal), $"expected AKIA-prefixed access key id, got {Py.Repr(keyId)}");
        Ensure(!string.IsNullOrEmpty(key.SecretAccessKey), "expected a SecretAccessKey in the CreateAccessKey response");
        Ensure(key.Status.Value == "Active", $"expected new access key Active, got {Py.Repr(key.Status.Value)}");
        Ensure(key.UserName == user, "key['UserName'] == user");

        var listed = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })).AccessKeyMetadata ?? []);
        Ensure(listed.Any(k => k.AccessKeyId == keyId), $"created access key {keyId} not present in ListAccessKeys: {Py.Repr(listed)}");

        // positive control: while the key is live, GetAccessKeyLastUsed (a different
        // op than Create/List/Delete) resolves it back to the owning user.
        var live = await iam.GetAccessKeyLastUsedAsync(new GetAccessKeyLastUsedRequest { AccessKeyId = keyId });
        Ensure(live.UserName == user, $"expected GetAccessKeyLastUsed to resolve {keyId} to {Py.Repr(user)}, got {Py.Repr(live.UserName)}");

        await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = keyId });

        var after = ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = user })).AccessKeyMetadata ?? []);
        Ensure(!(after.Any(k => k.AccessKeyId == keyId)), $"access key {keyId} still listed after DeleteAccessKey: {Py.Repr(after)}");

        // gone via a second, independent op. Measured against real AWS: unlike
        // ListAccessKeys/UpdateAccessKey, GetAccessKeyLastUsed reports AccessDenied
        // (not NoSuchEntity) once the id no longer resolves to an owning user.
        var (code, message) = await Error(() => iam.GetAccessKeyLastUsedAsync(new GetAccessKeyLastUsedRequest { AccessKeyId = keyId }));
        Ensure(code == "AccessDenied", $"expected AccessDenied from GetAccessKeyLastUsed on a deleted key, got {Py.Repr(code)}");
        var callerArn = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var expected = $"User: {callerArn} is not authorized to perform iam:GetAccessKeyLastUsed on resource: access key {keyId}";
        Ensure(message == expected, $"GetAccessKeyLastUsed message: {Py.Repr(message)}");

        // a mutation on the dead id also fails, not just a read.
        (code, message) = await Error(() => iam.UpdateAccessKeyAsync(new UpdateAccessKeyRequest
        {
            UserName = user,
            AccessKeyId = keyId,
            Status = "Inactive",
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity from UpdateAccessKey on a deleted key, got {Py.Repr(code)}");
        Ensure(message == $"The Access Key with id {keyId} cannot be found.", $"UpdateAccessKey message: {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return (Error.Code, Error.Message) of the ClientError it must raise.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call succeeded with {Py.Repr(result)}");
}
