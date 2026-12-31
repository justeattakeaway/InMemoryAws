// Translated from behavioral/iam/check_delete_role_with_attached_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-role-with-attached-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteRoleWithAttachedPolicy
{
    private static readonly string MinimalTrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private static readonly string MinimalPolicyDocument = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = "iam:GetUser",
            ["Resource"] = "arn:aws:iam::*:user/sim2real-behav-*",
        }),
    });

    private const string ErrDeleteConflict = "DeleteConflict";
    private const string ErrNoSuchEntity = "NoSuchEntity";

    /// <summary>
    /// DeleteRole while a managed policy is attached raises DeleteConflict, the role and the attachment
    /// both survive the rejected delete, and once the policy is detached the identical DeleteRole call
    /// succeeds and the role is gone.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-role-with-attached-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        var path = $"/sim2real/{FidelityContext.UniqueName("p-")}/";
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = path });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-"),
            PolicyDocument = MinimalPolicyDocument,
            Path = "/",
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = role, PolicyArn = arn });
        ctx.OnCleanup(() => Ignore(
            () => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = arn }),
            "NoSuchEntity"));

        // The refusal is graded on code + 4xx (AWS answers 409) + the exact message.
        var refusal = await Error(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        AssertError(refusal, ErrDeleteConflict, 409);
        var conflict = "Cannot delete entity, must detach all policies first.";
        Ensure(refusal.Message == conflict, $"expected {Py.Repr(conflict)}, got {Py.Repr(refusal)}");

        // Effect absent: the rejected delete must not have touched the role or its attachment.
        var stillThere = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.RoleName;
        Ensure(stillThere == role, $"role should survive a rejected delete, got {Py.Repr(stillThere)}");
        var attached = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToHashSet();
        Ensure(attached.Contains(arn), $"policy {arn} should still be attached after the rejected delete");

        // Restore: detach the one thing that was blocking the delete, then reissue the identical call.
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = arn });
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role });
        // Gone: GetRole NoSuchEntity, the path lists nothing, tagging the dead role fails.
        var gone = $"The role with name {role} cannot be found.";
        refusal = await Error(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = role }));
        AssertError(refusal, ErrNoSuchEntity, 404);
        Ensure(refusal.Message == gone, $"GetRole: expected {Py.Repr(gone)}, got {Py.Repr(refusal)}");

        var listed = new List<string>();
        await foreach (var page in iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = path }).Responses)
        {
            foreach (var r in (page.Roles ?? []))
            {
                listed.Add(r.RoleName);
            }
        }

        Ensure(listed.Count == 0, $"deleted role still listed under its path: {Py.Repr(listed)}");
        refusal = await Error(() => iam.TagRoleAsync(new TagRoleRequest { RoleName = role, Tags = [new Tag { Key = "after-delete", Value = "1" }] }));
        AssertError(refusal, ErrNoSuchEntity, 404);
        Ensure(refusal.Message == gone, $"TagRole: expected {Py.Repr(gone)}, got {Py.Repr(refusal)}");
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
