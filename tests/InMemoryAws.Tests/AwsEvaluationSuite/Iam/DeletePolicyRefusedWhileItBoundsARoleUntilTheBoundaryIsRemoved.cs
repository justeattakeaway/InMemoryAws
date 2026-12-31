// Translated from behavioral/iam/check_delete_policy_refused_while_it_bounds_a_role_until_the_boundary_is_removed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-policy-refused-while-it-bounds-a-role-until-the-boundary-is-removed</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletePolicyRefusedWhileItBoundsARoleUntilTheBoundaryIsRemoved
{
    private const string Check = "delete-policy-refused-while-it-bounds-a-role-until-the-boundary-is-removed";

    private const string ErrDeleteConflict = "DeleteConflict";
    private const string ErrNoSuchEntity = "NoSuchEntity";

    private static readonly string TrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private static readonly string BoundaryDocument = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = new JsonArray("logs:*", "s3:GetObject"),
            ["Resource"] = "*",
        }),
    });

    /// <summary>
    /// A managed policy set as a role's permissions boundary counts as a boundary use, not an attachment,
    /// yet DeletePolicy is refused with DeleteConflict while it bounds the role; after
    /// DeleteRolePermissionsBoundary the identical DeletePolicy succeeds and the role survives.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-policy-refused-while-it-bounds-a-role-until-the-boundary-is-removed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var path = $"/bounded/{FidelityContext.UniqueName("p-")}/";
        var policyName = FidelityContext.UniqueName("sim2real-behav-boundary-");
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = BoundaryDocument,
            Path = path,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => Ignore(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }), "NoSuchEntity"));
        var role = FidelityContext.UniqueName("sim2real-behav-bounded-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = TrustPolicy,
            Path = path,
            PermissionsBoundary = arn,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = role }),
            "NoSuchEntity"));

        var boundary = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.PermissionsBoundary;
        var expectedBoundary = new AttachedPermissionsBoundary { PermissionsBoundaryType = "Policy", PermissionsBoundaryArn = arn };
        Ensure(Py.Equal(boundary, expectedBoundary), $"GetRole PermissionsBoundary {Py.Repr(boundary)}, expected {Py.Repr(expectedBoundary)}");
        var policy = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy;
        var counts = (policy.AttachmentCount!.Value, policy.PermissionsBoundaryUsageCount!.Value);
        Ensure(counts == (0, 1), $"GetPolicy (AttachmentCount, PermissionsBoundaryUsageCount) {Py.Repr(counts)}, expected (0, 1)");
        var attached = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role })).AttachedPolicies ?? []);
        Ensure(Py.Equal(attached, Array.Empty<object>()), $"a boundary is not an attachment, but ListAttachedRolePolicies lists {Py.Repr(attached)}");

        var refusal = await Error(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
        AssertError(refusal, ErrDeleteConflict, 409);
        var conflict = "Cannot delete a policy attached to entities.";
        Ensure(refusal.Message == conflict, $"expected {Py.Repr(conflict)}, got {Py.Repr(refusal)}");
        // Effect absent: the policy and the boundary both survive the rejected delete.
        Ensure(
            (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy.Arn == arn,
            "the policy did not survive a rejected delete");
        boundary = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.PermissionsBoundary;
        Ensure(Py.Equal(boundary, expectedBoundary), $"after the rejected delete PermissionsBoundary is {Py.Repr(boundary)}");

        // Restore: remove the boundary, then reissue the identical call.
        await iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = role });
        var roleAfter = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role;
        Ensure(roleAfter.PermissionsBoundary is null, $"GetRole still reports {Py.Repr(roleAfter.PermissionsBoundary)}");
        var usage = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy.PermissionsBoundaryUsageCount!.Value;
        Ensure(usage == 0, $"PermissionsBoundaryUsageCount after the boundary is removed {Py.Repr(usage)}, expected 0");
        await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn });
        var gone = $"Policy {arn} was not found.";
        refusal = await Error(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn }));
        AssertError(refusal, ErrNoSuchEntity, 404);
        Ensure(refusal.Message == gone, $"GetPolicy: expected {Py.Repr(gone)}, got {Py.Repr(refusal)}");
        Ensure(
            (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.RoleName == role,
            "the role did not survive its boundary's deletion");
    }

    /// <summary>
    /// Call fn() and return its ClientError response; a call that succeeds raises AssertionError.
    /// </summary>
    private static async Task<AmazonServiceException> Error<T>(Func<Task<T>> fn)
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

        throw Fail($"expected the call to be rejected, but it succeeded: {Py.Repr(result)}");
    }

    /// <summary>
    /// Grade a refusal on code + HTTP status class (AWS answers `status`) + a non-empty message.
    /// </summary>
    private static void AssertError(AmazonServiceException resp, string code, int status)
    {
        var err = resp;
        var gotStatus = (int)resp.StatusCode;
        Ensure(err.ErrorCode == code, $"expected {code}, got {Py.Repr(err.ErrorCode)}");
        Ensure(gotStatus / 100 == status / 100, $"expected HTTP {status / 100}xx for {code}, got {Py.Repr(gotStatus)}");
        Ensure(!string.IsNullOrEmpty(err.Message), $"expected a non-empty {code} message, got {Py.Repr(err)}");
    }
}
