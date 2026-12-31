// Translated from behavioral/iam/check_op_contract_detach_group_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-detachGroupPolicy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDetachGroupPolicy
{
    private const string DenyAllPolicyArn = "arn:aws:iam::aws:policy/AWSDenyAll";

    /// <summary>
    /// DetachGroupPolicy removes the attachment; NoSuchEntity when the policy isn't attached.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-detachGroupPolicy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var groupName = FidelityContext.UniqueName("sim2real-behav-grp-detach-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));

        await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = groupName, PolicyArn = DenyAllPolicyArn });
        var attached = ((await iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest { GroupName = groupName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(attached.Contains(DenyAllPolicyArn), $"expected {DenyAllPolicyArn} attached, got {Py.Repr(attached)}");

        // success path
        var resp = await iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = groupName, PolicyArn = DenyAllPolicyArn });
        var status = (int)resp.HttpStatusCode;
        Ensure(status == 200, $"expected HTTP 200 from DetachGroupPolicy, got {status}");
        var attachedAfter = ((await iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest { GroupName = groupName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(!attachedAfter.Contains(DenyAllPolicyArn), $"expected {DenyAllPolicyArn} detached, still present in {Py.Repr(attachedAfter)}");

        // error boundary: detaching a policy that is not currently attached -> NoSuchEntityException
        var (code, codeMsg) = await ClientError(() => iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest
        {
            GroupName = groupName,
            PolicyArn = DenyAllPolicyArn,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        Ensure(codeMsg == $"Policy {DenyAllPolicyArn} was not found.", $"unexpected error message {Py.Repr(codeMsg)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
