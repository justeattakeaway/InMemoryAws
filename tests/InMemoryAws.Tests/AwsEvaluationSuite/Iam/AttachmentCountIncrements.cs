// Translated from behavioral/iam/check_attachment_count_increments.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.attachment-count-increments</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttachmentCountIncrements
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

    /// <summary>
    /// AttachmentCount on policy metadata tracks the live number of entities the policy is attached to: it
    /// rises by one per attach and falls by one per detach — not a fixed 0-or-1.
    /// </summary>
    [Test]
    [DisplayName("iam.attachment-count-increments")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-pol-"),
            PolicyDocument = MinimalPolicyDocument,
            Path = "/",
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));

        async Task<int> AttachmentCount()
        {
            return (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = arn })).Policy.AttachmentCount!.Value;
        }

        var before = await AttachmentCount();
        Ensure(before == 0, $"expected AttachmentCount 0 before any attachment, got {before}");

        var roleA = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleA, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleA }));
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleA, PolicyArn = arn });
        ctx.OnCleanup(() => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleA, PolicyArn = arn }));
        var afterFirst = await AttachmentCount();
        Ensure(afterFirst == 1, $"expected AttachmentCount 1 after first attach, got {afterFirst}");

        var roleB = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleB, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleB }));
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleB, PolicyArn = arn });
        ctx.OnCleanup(() => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleB, PolicyArn = arn }));
        var afterSecond = await AttachmentCount();
        Ensure(afterSecond == 2, $"expected AttachmentCount 2 after second attach, got {afterSecond}");

        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleA, PolicyArn = arn });
        var afterDetach = await AttachmentCount();
        Ensure(afterDetach == 1, $"expected AttachmentCount 1 after detaching one of two, got {afterDetach}");
    }
}
