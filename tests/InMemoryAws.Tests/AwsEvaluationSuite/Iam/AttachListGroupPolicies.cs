// Translated from behavioral/iam/check_attach_list_group_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.attach-list-group-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttachListGroupPolicies
{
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

    /// <summary>
    /// AttachGroupPolicy -&gt; ListAttachedGroupPolicies shows the attachment, and only it.
    /// </summary>
    [Test]
    [DisplayName("iam.attach-list-group-policies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var group = FidelityContext.UniqueName("sim2real-behav-grp-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }));

        var before = ((await iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest { GroupName = group })).AttachedPolicies ?? []);
        Ensure(Py.Equal(before, Array.Empty<object>()), $"expected a freshly created group to have no attached policies, got {Py.Repr(before)}");

        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-"),
            PolicyDocument = MinimalPolicyDocument,
            Path = "/",
            Tags = [new Tag { Key = "sim2real", Value = "attach-list-group-policies" }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
        await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = group, PolicyArn = arn });
        ctx.OnCleanup(() => iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = group, PolicyArn = arn }));

        var resp = await iam.ListAttachedGroupPoliciesAsync(new ListAttachedGroupPoliciesRequest { GroupName = group });
        var attachedArns = (resp.AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList();
        Ensure(attachedArns.SequenceEqual([arn]), $"expected exactly [{arn}] attached, got {Py.Repr(attachedArns)}");
    }
}
