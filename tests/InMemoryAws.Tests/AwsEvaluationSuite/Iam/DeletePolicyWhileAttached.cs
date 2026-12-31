// Translated from behavioral/iam/check_delete_policy_while_attached.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-policy-while-attached</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletePolicyWhileAttached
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

    private const string Check = "delete-policy-while-attached";

    private const string ErrDeleteConflict = "DeleteConflict";
    private const string ErrNoSuchEntity = "NoSuchEntity";

    /// <summary>
    /// DeletePolicy while attached to a role raises DeleteConflict, the policy survives intact and still
    /// attached, and once detached the identical delete succeeds and the policy is gone.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-policy-while-attached")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            Path = "/",
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-"),
            PolicyDocument = MinimalPolicyDocument,
            Path = "/",
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => Ignore(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }), "NoSuchEntity"));
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = role, PolicyArn = arn });
        ctx.OnCleanup(() => Ignore(
            () => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = arn }),
            "NoSuchEntity"));

        // Break exactly one thing: try to delete a policy that is still attached.
        var (code, message) = await ErrorCode(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
        Ensure(code == ErrDeleteConflict, $"Expected {ErrDeleteConflict}, got {Py.Repr(code)}");
        Ensure(
            message == "Cannot delete a policy attached to entities.",
            $"expected the exact DeleteConflict message AWS returns, got {Py.Repr(message)}");

        // Effect absent: an independent read shows the policy survives, still attached.
        var stillThere = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy;
        Ensure(stillThere.Arn == arn, $"Expected policy {arn} to still exist, got {Py.Repr(stillThere)}");
        var attached = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role })).AttachedPolicies ?? []);
        Ensure(attached.Any(p => p.PolicyArn == arn), $"Expected {arn} to remain attached to {role}, got {Py.Repr(attached)}");

        // Restore: detach, then the identical delete call succeeds.
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = arn });
        await iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn });
        var (goneCode, goneMessage) = await ErrorCode(() => iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn }));
        Ensure(goneCode == ErrNoSuchEntity, $"Expected {ErrNoSuchEntity}, got {Py.Repr(goneCode)}");
        Ensure(
            goneMessage == $"Policy {stillThere.Arn} was not found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(goneMessage)}");
    }

    private static Task<(string Code, string Message)> ErrorCode(Func<Task> fn) =>
        IamFidelity.Error(fn, "expected the call to raise, but it succeeded");
}
