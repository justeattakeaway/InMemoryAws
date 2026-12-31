// Translated from behavioral/iam/check_op_contract_list_attached_group_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-listAttachedGroupPolicies</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListAttachedGroupPolicies
{
    private const string ManagedPolicyArn = "arn:aws:iam::aws:policy/AmazonS3ReadOnlyAccess";
    private const string ManagedPolicyName = "AmazonS3ReadOnlyAccess";

    /// <summary>
    /// ListAttachedGroupPolicies reflects exactly the managed policies attached to the group, with correct
    /// PolicyName/PolicyArn pairs; listing for a group that doesn't exist yields NoSuchEntityException.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-listAttachedGroupPolicies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var groupName = FidelityContext.UniqueName("sim2real-listagp-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));

        var empty = ((await iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest { GroupName = groupName })).AttachedPolicies ?? []);
        Ensure(Py.Equal(empty, Array.Empty<object>()), $"expected no attached policies on a fresh group, got {Py.Repr(empty)}");

        await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = groupName, PolicyArn = ManagedPolicyArn });
        ctx.OnCleanup(() => iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = groupName, PolicyArn = ManagedPolicyArn }));

        var attached = ((await iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest { GroupName = groupName })).AttachedPolicies ?? []);
        Ensure(attached.Count == 1, $"expected exactly 1 attached policy, got {Py.Repr(attached)}");
        Ensure(attached[0].PolicyArn == ManagedPolicyArn, $"expected PolicyArn {Py.Repr(ManagedPolicyArn)}, got {Py.Repr(attached[0].PolicyArn)}");
        Ensure(
            attached[0].PolicyName == ManagedPolicyName,
            $"expected PolicyName {Py.Repr(ManagedPolicyName)}, got {Py.Repr(attached[0].PolicyName)}");

        var missingGroup = FidelityContext.UniqueName("sim2real-listagp-missing-");
        var (code, message) = await Error(() => iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest
        {
            GroupName = missingGroup,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The group with name {missingGroup} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error code. An unexpected SUCCESS raises, because an emulator that
    /// lists policies for a group it never created is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected NoSuchEntity for a nonexistent group, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
