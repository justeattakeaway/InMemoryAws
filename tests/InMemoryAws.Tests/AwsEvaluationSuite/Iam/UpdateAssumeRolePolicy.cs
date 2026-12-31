// Translated from behavioral/iam/check_update_assume_role_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.update-assume-role-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateAssumeRolePolicy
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

    private const string Check = "update-assume-role-policy";

    /// <summary>
    /// UpdateAssumeRolePolicy changes the trust policy document.
    /// </summary>
    [Test]
    [DisplayName("iam.update-assume-role-policy")]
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
            Tags = [new Tag { Key = "sim2real-behav-check", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        var newTrust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        await iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest { RoleName = role, PolicyDocument = newTrust });
        var roleData = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role;
        JsonNode? trust = Document(roleData.AssumeRolePolicyDocument);

        if (Py.IsString(trust))
        {
            trust = JsonNode.Parse(Uri.UnescapeDataString(trust!.GetValue<string>()));
        }

        Ensure(
            Py.Equal(trust!["Statement"]![0]!["Principal"]!["Service"], "ec2.amazonaws.com"),
            $"expected updated trust principal ec2.amazonaws.com, got {Py.Str(trust)}");
    }
}
