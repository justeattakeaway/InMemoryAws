// Translated from behavioral/iam/check_role_arn_format.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.role-arn-format</summary>
[Category("AwsEvaluationSuite")]
public sealed class RoleArnFormat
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

    private const string Check = "role-arn-format";

    /// <summary>
    /// Role ARN follows the format arn:aws:iam::&lt;account&gt;:role/&lt;path&gt;&lt;name&gt;.
    /// </summary>
    [Test]
    [DisplayName("iam.role-arn-format")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var account = (await ctx.Sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        var name = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            Path = "/",
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }));
        var role = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = name })).Role;
        var arn = role.Arn;
        Ensure(arn.EndsWith($":role/{name}", StringComparison.Ordinal), $"ARN {arn} does not end with :role/{name}");
        var parts = arn.Split(":").ToList();
        Ensure(parts[0] == "arn", $"expected ARN prefix 'arn', got {Py.Repr(parts[0])} in {Py.Repr(arn)}");
        Ensure(parts[1] == "aws", $"expected partition 'aws', got {Py.Repr(parts[1])} in {Py.Repr(arn)}");
        Ensure(parts[2] == "iam", $"expected service 'iam', got {Py.Repr(parts[2])} in {Py.Repr(arn)}");
        Ensure(parts[3] == "", $"IAM is global so the ARN region field must be empty, got {Py.Repr(parts[3])} in {Py.Repr(arn)}");
        Ensure(parts[4] == account, $"ARN account field must equal the caller account {Py.Repr(account)}, got {Py.Repr(parts[4])} in {Py.Repr(arn)}");
    }
}
