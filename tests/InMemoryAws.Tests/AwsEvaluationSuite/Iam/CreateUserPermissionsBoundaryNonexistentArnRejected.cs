// Translated from behavioral/iam/check_create_user_permissions_boundary_nonexistent_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.create-user-permissions-boundary-nonexistent-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateUserPermissionsBoundaryNonexistentArnRejected
{
    private const string ValidBoundaryArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";

    /// <summary>
    /// CreateUser with a PermissionsBoundary ARN that names no policy is refused atomically -- no user is
    /// created -- while the identical call with a real managed policy succeeds.
    /// </summary>
    [Test]
    [DisplayName("iam.create-user-permissions-boundary-nonexistent-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var account = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var rejectedName = FidelityContext.UniqueName("sim2real-cupb-reject-");
        var bogusArn = $"arn:aws:iam::{account}:policy/sim2real-missing-{rejectedName}";
        var (code, message) = await Error(() => iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = rejectedName,
            PermissionsBoundary = bogusArn,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for a nonexistent boundary ARN, got {Py.Repr(code)}: {Py.Repr(message)}");
        var expected = $"Scope ARN: {bogusArn} does not exist or is not attachable.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // the rejected create must have produced no user at all, not merely one without a boundary
        var (leakCode, _) = await Error(() => iam.GetUserAsync(new GetUserRequest { UserName = rejectedName }));
        Ensure(leakCode == "NoSuchEntity", $"expected the rejected CreateUser to have created no user, but GetUser returned {Py.Repr(leakCode)}");

        // positive control: the identical shape of call with a real managed-policy ARN succeeds
        var acceptedName = FidelityContext.UniqueName("sim2real-cupb-accept-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = acceptedName, PermissionsBoundary = ValidBoundaryArn });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = acceptedName }));

        var user = (await iam.GetUserAsync(new GetUserRequest { UserName = acceptedName })).User;
        var actualBoundary = user.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            actualBoundary == ValidBoundaryArn,
            $"expected the inline boundary {Py.Repr(ValidBoundaryArn)} reflected on GetUser, got {Py.Repr(actualBoundary)}");
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the ClientError fn() raises; an unexpected success fails.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
}
