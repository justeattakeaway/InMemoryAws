// Translated from behavioral/iam/check_get_role_returns_tags_list_roles_omits_them.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.get-role-returns-tags-list-roles-omits-them</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetRoleReturnsTagsListRolesOmitsThem
{
    private static readonly string TrustDoc = Dumps(new JsonObject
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
    /// GetRole returns a role's Tags and Description as created, while ListRoles lists the same role
    /// without Tags; IaC drift checks rely on this split.
    /// </summary>
    [Test]
    [DisplayName("iam.get-role-returns-tags-list-roles-omits-them")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var suffix = FidelityContext.UniqueName("sim2real-behav-getrole");
        var rolePath = $"/{suffix}/";
        var roleName = $"{suffix}-role";
        var tagValue = FidelityContext.UniqueName("env-");
        var description = $"sim2real description {suffix}";

        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            Path = rolePath,
            AssumeRolePolicyDocument = TrustDoc,
            Description = description,
            Tags = [new Tag { Key = "Environment", Value = tagValue }],
        })).Role;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var got = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Dictionary<string, string> gotTags = (got.Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            gotTags.GetValueOrDefault("Environment") == tagValue,
            $"expected GetRole to echo tag Environment={Py.Repr(tagValue)}, got Tags={Py.Repr((got.Tags ?? []))}");
        Ensure(got.Description == description, $"expected GetRole Description {Py.Repr(description)}, got {Py.Repr(got.Description)}");

        var listed = await ListAll(iam, rolePath);
        Ensure(listed.Count == 1, $"expected exactly 1 role under {Py.Repr(rolePath)}, got {Py.Repr(listed)}");
        var summary = listed[0];
        Ensure(summary.Arn == created.Arn, $"listed Arn {Py.Repr(summary.Arn)} != created Arn {Py.Repr(created.Arn)}");
        Ensure(
            summary.Tags is null || (summary.Tags ?? []).Count == 0,
            $"expected ListRoles to omit Tags for a tagged role, got {Py.Repr((summary.Tags ?? []))}");
    }

    private static async Task<List<Role>> ListAll(AmazonIdentityManagementServiceClient iam, string pathPrefix)
    {
        List<Role> outValue = [];

        await foreach (var page in iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = pathPrefix }).Responses)
        {
            outValue.AddRange((page.Roles ?? []));
        }

        return outValue;
    }
}
