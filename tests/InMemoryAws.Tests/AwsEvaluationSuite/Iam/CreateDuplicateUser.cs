// Translated from behavioral/iam/check_create_duplicate_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.create-duplicate-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateDuplicateUser
{
    private const string ErrEntityAlreadyExists = "EntityAlreadyExists";

    /// <summary>
    /// Creating a user with an existing name raises EntityAlreadyExists, the rejected duplicate call leaves
    /// the original user's identity untouched, and once that user is gone the identical CreateUser call
    /// succeeds again.
    /// </summary>
    [Test]
    [DisplayName("iam.create-duplicate-user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-user-");
        var originalId = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Path = "/" })).User.UserId;
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name }));

        string? message = null;
        string? code = null;
        try
        {
            await iam.CreateUserAsync(new CreateUserRequest { UserName = name });
            code = null;
            message = null;
        }
        catch (AmazonServiceException exc)
        {
            code = exc.ErrorCode;
            message = exc.Message;
        }

        Ensure(code == ErrEntityAlreadyExists, $"expected {ErrEntityAlreadyExists}, got {Py.Repr(code)}");
        Ensure(
            message == $"User with name {name} already exists.",
            $"expected the exact EntityAlreadyExists message AWS returns, got {Py.Repr(message)}");

        // Independent read: the rejected duplicate must not have altered the original user.
        var currentId = (await iam.GetUserAsync(new GetUserRequest { UserName = name })).User.UserId;
        Ensure(
            currentId == originalId,
            $"rejected duplicate CreateUser must not alter the original user: expected UserId {Py.Repr(originalId)}, got {Py.Repr(currentId)}");

        // Restore: once the original is gone, the identical call must succeed again, and IAM must
        // mint a fresh UserId rather than reusing the deleted one's.
        await iam.DeleteUserAsync(new DeleteUserRequest { UserName = name });
        var recreatedId = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name, Path = "/" })).User.UserId;
        Ensure(recreatedId != originalId, $"expected a freshly minted UserId after recreation, got the original {Py.Repr(originalId)} again");
    }
}
