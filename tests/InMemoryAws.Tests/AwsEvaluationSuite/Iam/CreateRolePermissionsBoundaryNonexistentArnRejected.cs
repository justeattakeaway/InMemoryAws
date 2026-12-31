// Translated from behavioral/iam/check_create_role_permissions_boundary_nonexistent_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.create-role-permissions-boundary-nonexistent-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateRolePermissionsBoundaryNonexistentArnRejected
{
    private static readonly string TrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private const string ValidBoundaryArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";

    /// <summary>
    /// CreateRole with a PermissionsBoundary ARN that names no policy is refused atomically -- no role is
    /// created -- while the identical call with a real managed policy succeeds.
    /// </summary>
    [Test]
    [DisplayName("iam.create-role-permissions-boundary-nonexistent-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var account = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var rejectedName = FidelityContext.UniqueName("sim2real-crpb-reject-");
        var bogusArn = $"arn:aws:iam::{account}:policy/sim2real-missing-{rejectedName}";
        var (code, message) = await Error(() => iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = rejectedName,
            AssumeRolePolicyDocument = TrustPolicy,
            PermissionsBoundary = bogusArn,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for a nonexistent boundary ARN, got {Py.Repr(code)}: {Py.Repr(message)}");
        var expected = $"Scope ARN: {bogusArn} does not exist or is not attachable.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // the rejected create must have produced no role at all, not merely one without a boundary
        var (leakCode, _) = await Error(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = rejectedName }));
        Ensure(leakCode == "NoSuchEntity", $"expected the rejected CreateRole to have created no role, but GetRole returned {Py.Repr(leakCode)}");

        // positive control: the identical shape of call with a real managed-policy ARN succeeds
        var acceptedName = FidelityContext.UniqueName("sim2real-crpb-accept-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = acceptedName,
            AssumeRolePolicyDocument = TrustPolicy,
            PermissionsBoundary = ValidBoundaryArn,
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = acceptedName }));

        var role = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = acceptedName })).Role;
        var actualBoundary = role.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            actualBoundary == ValidBoundaryArn,
            $"expected the inline boundary {Py.Repr(ValidBoundaryArn)} reflected on GetRole, got {Py.Repr(actualBoundary)}");
    }

    /// <summary>
    /// (Error.Code, Error.Message) of the ClientError fn() raises; an unexpected success fails.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
}
