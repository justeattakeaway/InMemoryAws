// Translated from behavioral/iam/check_op_contract_detach_role_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-detachRolePolicy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDetachRolePolicy
{
    private const string Check = "op-contract-detachRolePolicy";

    private static readonly JsonNode? TrustPolicy = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    };
    private const string DenyAllPolicyArn = "arn:aws:iam::aws:policy/AWSDenyAll";

    /// <summary>
    /// DetachRolePolicy removes the attachment; NoSuchEntity when the policy isn't attached; the rejection
    /// is a state check, not a permanent break -- the identical call succeeds once re-attached.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-detachRolePolicy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var roleName = FidelityContext.UniqueName("sim2real-behav-role-detach-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(TrustPolicy),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = DenyAllPolicyArn });
        var attached = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(attached.Contains(DenyAllPolicyArn), $"expected {DenyAllPolicyArn} attached, got {Py.Repr(attached)}");

        // success path
        var resp = await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = DenyAllPolicyArn });
        var status = (int)resp.HttpStatusCode;
        Ensure(status == 200, $"expected HTTP 200 from DetachRolePolicy, got {status}");
        var attachedAfter = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(!attachedAfter.Contains(DenyAllPolicyArn), $"expected detached, still attached: {Py.Repr(attachedAfter)}");

        // error boundary: detaching a policy that is not currently attached -> NoSuchEntityException
        var (code, codeMsg) = await ClientError(() => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest
        {
            RoleName = roleName,
            PolicyArn = DenyAllPolicyArn,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        Ensure(codeMsg == $"Policy {DenyAllPolicyArn} was not found.", $"unexpected error message {Py.Repr(codeMsg)}");

        // restore: prove the refusal tracks attachment state rather than a permanent break -- the
        // identical call succeeds again once the policy is re-attached.
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = DenyAllPolicyArn });
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = DenyAllPolicyArn });
        var attachedFinal = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(!attachedFinal.Contains(DenyAllPolicyArn), $"expected detached after restore, still attached: {Py.Repr(attachedFinal)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
