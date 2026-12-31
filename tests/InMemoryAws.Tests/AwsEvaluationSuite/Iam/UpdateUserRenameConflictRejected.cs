// Translated from behavioral/iam/check_update_user_rename_conflict_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-user-rename-conflict-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateUserRenameConflictRejected
{
    /// <summary>
    /// UpdateUser must reject renaming a user to a UserName that already exists, with
    /// EntityAlreadyExistsException, and leave both users' identities untouched; the identical call
    /// succeeds (positive control) once the target name is free.
    /// </summary>
    [Test]
    [DisplayName("iam.update-user-rename-conflict-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userA = FidelityContext.UniqueName("sim2real-behav-usr-a-");
        var userB = FidelityContext.UniqueName("sim2real-behav-usr-b-");

        var createdA = (await iam.CreateUserAsync(new CreateUserRequest { UserName = userA })).User;
        var currentA = new Dictionary<string, string> { ["name"] = userA };
        ctx.OnCleanup(() => SafeDelete(iam, currentA["name"]));
        var createdB = (await iam.CreateUserAsync(new CreateUserRequest { UserName = userB })).User;
        ctx.OnCleanup(() => SafeDelete(iam, userB));

        var err = await ClientError(() => iam.UpdateUserAsync(new UpdateUserRequest { UserName = userA, NewUserName = userB }));
        // IAM's wire error code omits the "Exception" suffix present on the botocore
        // exception class name (the class is EntityAlreadyExistsException, but the
        // response Error.Code is "EntityAlreadyExists").
        Ensure(err.ErrorCode == "EntityAlreadyExists", $"expected EntityAlreadyExists, got {Py.Repr(err)}");
        var expectedMsg = $"User with name {userB} already exists.";
        Ensure(err.Message == expectedMsg, Py.Repr((err.Message, expectedMsg)));

        // both original identities must still resolve untouched, by UserId/Arn — not
        // merely by the query's own UserName parameter echoing back.
        var afterA = (await iam.GetUserAsync(new GetUserRequest { UserName = userA })).User;
        Ensure(afterA.UserId == createdA.UserId, Py.Repr((afterA.UserId, createdA.UserId)));
        Ensure(afterA.Arn == createdA.Arn, Py.Repr((afterA.Arn, createdA.Arn)));
        var afterB = (await iam.GetUserAsync(new GetUserRequest { UserName = userB })).User;
        Ensure(afterB.UserId == createdB.UserId, Py.Repr((afterB.UserId, createdB.UserId)));
        Ensure(afterB.Arn == createdB.Arn, Py.Repr((afterB.Arn, createdB.Arn)));

        // positive control: renaming to a genuinely free name succeeds, and the old
        // name is released.
        var freeName = FidelityContext.UniqueName("sim2real-behav-usr-free-");
        await iam.UpdateUserAsync(new UpdateUserRequest { UserName = userA, NewUserName = freeName });
        currentA["name"] = freeName;
        var renamed = (await iam.GetUserAsync(new GetUserRequest { UserName = freeName })).User;
        Ensure(renamed.UserId == createdA.UserId, Py.Repr((renamed.UserId, createdA.UserId)));
        var stale = await ClientError(() => iam.GetUserAsync(new GetUserRequest { UserName = userA }));
        Ensure(stale.ErrorCode == "NoSuchEntity", $"expected NoSuchEntity, got {Py.Repr(stale)}");
        var staleMsg = $"The user with name {userA} cannot be found.";
        Ensure(stale.Message == staleMsg, Py.Repr((stale.Message, staleMsg)));
    }

    /// <summary>
    /// Call fn(); return its botocore Error dict. An unexpected SUCCESS raises.
    /// </summary>
    private static async Task<AmazonServiceException> ClientError<T>(Func<Task<T>> fn)
    {
        T result = default!;
        try
        {
            result = await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc;
        }

        throw Fail($"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
    }

    private static async Task SafeDelete(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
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
}
