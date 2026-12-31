// Translated from behavioral/iam/check_user_permissions_boundary_lifecycle.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.user-permissions-boundary-lifecycle</summary>
[Category("AwsEvaluationSuite")]
public sealed class UserPermissionsBoundaryLifecycle
{
    private const string Check = "user-permissions-boundary-lifecycle";

    /// <summary>
    /// A user's permissions boundary attaches, is reflected on GetUser, and clears on delete.
    /// </summary>
    [Test]
    [DisplayName("iam.user-permissions-boundary-lifecycle")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-behav-boundaryuser-");
        var policyName = FidelityContext.UniqueName("sim2real-behav-userboundarypolicy-");

        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real-check", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        JsonNode? boundaryDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
        };
        var boundaryArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = Dumps(boundaryDoc),
            Tags = [new Tag { Key = "sim2real-check", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = boundaryArn }));

        var got = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        Ensure(got.PermissionsBoundary is null, $"new user must not have a boundary set, got {Py.Repr(got.PermissionsBoundary)}");

        await iam.PutUserPermissionsBoundaryAsync(new PutUserPermissionsBoundaryRequest { UserName = userName, PermissionsBoundary = boundaryArn });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest { UserName = userName }),
            "NoSuchEntity"));

        got = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        Ensure(
            got.PermissionsBoundary.PermissionsBoundaryArn == boundaryArn,
            $"expected boundary arn {Py.Repr(boundaryArn)}, got {Py.Repr(got.PermissionsBoundary)}");
        Ensure(
            got.PermissionsBoundary.PermissionsBoundaryType.Value == "Policy",
            $"expected boundary type 'Policy', got {Py.Repr(got.PermissionsBoundary.PermissionsBoundaryType?.Value)}");

        await iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest { UserName = userName });

        got = (await iam.GetUserAsync(new GetUserRequest { UserName = userName })).User;
        Ensure(got.PermissionsBoundary is null, $"expected boundary gone after delete, got {Py.Repr(got.PermissionsBoundary)}");
    }
}
