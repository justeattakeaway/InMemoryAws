// Translated from behavioral/iam/check_put_get_role_inline_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.put-get-role-inline-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutGetRoleInlinePolicy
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
    /// PutRolePolicy -&gt; GetRolePolicy returns the document.
    /// </summary>
    [Test]
    [DisplayName("iam.put-get-role-inline-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        var polName = "sim2real-behav-inline-test";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = polName, PolicyDocument = MinimalPolicyDocument });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = polName }));
        var resp = await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = role, PolicyName = polName });
        Ensure(resp.RoleName == role, $"expected RoleName {Py.Repr(role)}, got {Py.Repr(resp.RoleName)}");
        Ensure(resp.PolicyName == polName, $"expected PolicyName {Py.Repr(polName)}, got {Py.Repr(resp.PolicyName)}");
        JsonNode? doc = Document(resp.PolicyDocument);

        if (Py.IsString(doc))
        {
            doc = JsonNode.Parse(Uri.UnescapeDataString(doc!.GetValue<string>()));
        }

        JsonNode? stmt = doc!["Statement"]![0];
        Ensure(Py.Equal(stmt!["Effect"], "Allow"), $"expected Effect 'Allow', got {Py.Repr(stmt?["Effect"])}");
        Ensure(Py.Equal(stmt!["Action"], "iam:GetUser"), $"expected Action 'iam:GetUser', got {Py.Repr(stmt?["Action"])}");
        Ensure(
            Py.Equal(stmt!["Resource"], "arn:aws:iam::*:user/sim2real-behav-*"),
            $"expected Resource 'arn:aws:iam::*:user/sim2real-behav-*', got {Py.Repr(stmt?["Resource"])}");
    }
}
