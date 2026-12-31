// Translated from behavioral/iam/check_role_with_path.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.role-with-path</summary>
[Category("AwsEvaluationSuite")]
public sealed class RoleWithPath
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

    /// <summary>
    /// CreateRole with Path includes path in ARN and GetRole response.
    /// </summary>
    [Test]
    [DisplayName("iam.role-with-path")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-role-");
        var path = "/sim2real/testing/";
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            Path = path,
            Tags = [new Tag { Key = "sim2real-check", Value = "role-with-path" }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }));
        var role = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = name })).Role;
        Ensure(role.Path == path, $"expected Path {Py.Repr(path)}, got {Py.Repr(role.Path)}");
        var expectedArnFragment = $":role{path}{name}";
        Ensure(
            role.Arn.Contains(expectedArnFragment, StringComparison.Ordinal),
            $"expected {Py.Repr(expectedArnFragment)} in Arn, got {Py.Repr(role.Arn)}");
    }
}
