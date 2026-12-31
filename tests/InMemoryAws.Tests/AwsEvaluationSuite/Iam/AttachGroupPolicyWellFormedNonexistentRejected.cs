// Translated from behavioral/iam/check_attach_group_policy_well_formed_nonexistent_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.attach-group-policy-well-formed-nonexistent-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttachGroupPolicyWellFormedNonexistentRejected
{
    private const string ValidPolicyArn = "arn:aws:iam::aws:policy/ReadOnlyAccess";

    /// <summary>
    /// AttachGroupPolicy rejects a well-formed PolicyArn in the caller's own account namespace that names
    /// no real customer-managed policy with the exact NoSuchEntity message, leaving no attachment; an AWS
    /// managed policy on the same group attaches cleanly.
    /// </summary>
    [Test]
    [DisplayName("iam.attach-group-policy-well-formed-nonexistent-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var groupName = FidelityContext.UniqueName("sim2real-grp-attachunk-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));

        var neverCreatedName = FidelityContext.UniqueName("sim2real-pol-never-created-");
        var bogusArn = $"arn:aws:iam::{ctx.Account}:policy/{neverCreatedName}";

        var (code, message) = await Error(() => iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest
        {
            GroupName = groupName,
            PolicyArn = bogusArn,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"Policy {bogusArn} does not exist or is not attachable.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // Effect absent: the rejected attach left no attachment on the group.
        var attached = ((await iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest { GroupName = groupName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(attached.Count == 0, $"expected no attached policies after the rejected attach, got {Py.Repr(attached)}");

        // Positive control: a real AWS managed policy on the same group attaches cleanly.
        await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = groupName, PolicyArn = ValidPolicyArn });
        var attachedAfter = ((await iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest { GroupName = groupName })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(attachedAfter.SequenceEqual([ValidPolicyArn]), $"expected only {ValidPolicyArn} attached, got {Py.Repr(attachedAfter)}");
        await iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = groupName, PolicyArn = ValidPolicyArn });
    }

    /// <summary>
    /// Call fn(); return the (code, message) of the ClientError it raises. An unexpected SUCCESS raises,
    /// because an emulator ACCEPTING input real AWS refuses is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects a well-formed but nonexistent policy ARN, but it SUCCEEDED and returned {Py.Repr(result)}");
}
