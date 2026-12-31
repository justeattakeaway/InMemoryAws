// Translated from behavioral/iam/check_list_roles_by_path_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-roles-by-path-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListRolesByPathPrefix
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

    private const string Check = "list-roles-by-path-prefix";

    /// <summary>
    /// ListRoles with PathPrefix filters to roles under that path.
    /// </summary>
    [Test]
    [DisplayName("iam.list-roles-by-path-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var path = $"/sim2real/{FidelityContext.UniqueName("pathtest-")}/";
        List<Tag> tags = [new Tag { Key = "sim2real", Value = Check }];
        var name1 = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name1,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            Path = path,
            Tags = tags,
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name1 }));
        var name2 = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = name2, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/", Tags = tags });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name2 }));
        var pages = iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = path }).Responses;

        var roleNames = new List<string>();
        await foreach (var page in pages)
        {
            foreach (var r in (page.Roles ?? []))
            {
                roleNames.Add(r.RoleName);
            }
        }

        Ensure(roleNames.Contains(name1), $"expected {name1} under {path} in {Py.Repr(roleNames)}");
        Ensure(!roleNames.Contains(name2), $"expected {name2} (Path=/) excluded by PathPrefix={path}, got {Py.Repr(roleNames)}");
    }
}
