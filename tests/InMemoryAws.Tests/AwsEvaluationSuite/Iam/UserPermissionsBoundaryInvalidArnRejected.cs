// Translated from behavioral/iam/check_user_permissions_boundary_invalid_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.user-permissions-boundary-invalid-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UserPermissionsBoundaryInvalidArnRejected
{
    private const string ValidBoundaryArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";
    private const string MsgBogus = "Scope ARN: {arn} does not exist or is not attachable.";

    /// <summary>
    /// PutUserPermissionsBoundary with a nonexistent policy ARN is rejected with NoSuchEntity and leaves
    /// the user's boundary state untouched; the same call with a real managed-policy ARN (positive control)
    /// succeeds and is visible on GetUser.
    /// </summary>
    [Test]
    [DisplayName("iam.user-permissions-boundary-invalid-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var accountId = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var bogusArn = $"arn:aws:iam::{accountId}:policy/sim2real-does-not-exist-boundary";

        AmazonServiceException err = default!;
        PutUserPermissionsBoundaryResponse result = default!;
        var succeeded1 = false;
        try
        {
            result = await iam.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest
            {
                UserName = userName,
                PermissionsBoundary = bogusArn,
            });
            succeeded1 = true;
        }
        catch (AmazonServiceException e)
        {
            err = e;
        }

        if (succeeded1)
        {
            throw Fail($"expected the bogus boundary ARN to be rejected, but it SUCCEEDED: {Py.Repr(result)}");
        }

        Ensure(err.ErrorCode == "NoSuchEntity", $"expected NoSuchEntity for bogus boundary ARN, got {Py.Repr(err)}");
        var expectedMsg = MsgBogus.Replace("{arn}", bogusArn, StringComparison.Ordinal);
        Ensure(err.Message == expectedMsg, Py.Repr((err.Message, expectedMsg)));

        // the forbidden effect did not happen: user still has no boundary
        var user = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        Ensure(
            user.PermissionsBoundary is null,
            $"expected no PermissionsBoundary after rejected PutUserPermissionsBoundary, got {Py.Repr(user.PermissionsBoundary)}");

        // positive control: the identical call with a real managed policy ARN succeeds
        await iam.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest
        {
            UserName = userName,
            PermissionsBoundary = ValidBoundaryArn,
        });
        var user2 = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        var actualBoundaryArn = user2.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            actualBoundaryArn == ValidBoundaryArn,
            $"expected PermissionsBoundaryArn {Py.Repr(ValidBoundaryArn)}, got {Py.Repr(actualBoundaryArn)}");
    }
}
