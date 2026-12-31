// Translated from behavioral/iam/check_list_role_inline_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-role-inline-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListRoleInlinePolicies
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

    private const string Check = "list-role-inline-policies";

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
    /// ListRolePolicies returns exactly the inline policy names put on the role, not truncated.
    /// </summary>
    [Test]
    [DisplayName("iam.list-role-inline-policies")]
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
        var polName = "sim2real-behav-inline-list";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = polName, PolicyDocument = MinimalPolicyDocument });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = polName }));
        var resp = await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = role });
        Ensure((resp.PolicyNames ?? []).SequenceEqual([polName]), $"expected exactly [{polName}], got {Py.Repr((resp.PolicyNames ?? []))}");
        Ensure(resp.IsTruncated!.Value == false, $"expected IsTruncated False, got {Py.Repr(resp.IsTruncated)}");
    }
}
