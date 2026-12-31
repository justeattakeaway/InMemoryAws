// Translated from behavioral/iam/check_list_roles_item_agrees_with_get_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-roles-item-agrees-with-get-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListRolesItemAgreesWithGetRole
{
    private const string Check = "list-roles-item-agrees-with-get-role";

    private static readonly JsonNode? Trust = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    };

    private static readonly JsonNode? Boundary = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = "*" }),
    };

    // Members a ListRoles item and the GetRole output must carry with equal values.
    private static readonly (string, string, string, string, string, string, string) Shared = ("Arn", "AssumeRolePolicyDocument", "CreateDate", "MaxSessionDuration", "Path", "RoleId", "RoleName");
    // Members the API reference says ListRoles leaves out of each item.
    private static readonly (string, string, string) ListOmits = ("PermissionsBoundary", "RoleLastUsed", "Tags");

    /// <summary>
    /// For each role, its ListRoles item and its GetRole output agree on every shared member, both carry
    /// MaxSigninSessionDuration (an IAM Role member beside MaxSessionDuration), and the item leaves out the
    /// permissions boundary, last-used data and tags GetRole returns. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_ListRoles.html
    /// </summary>
    [Test]
    [DisplayName("iam.list-roles-item-agrees-with-get-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var path = $"/{FidelityContext.UniqueName("sim2real-lr-")}/";
        List<Tag> tagSet = [new Tag { Key = "sim2real", Value = Check }];

        var boundaryName = FidelityContext.UniqueName("sim2real-lr-boundary-");
        var boundaryArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = boundaryName,
            PolicyDocument = Dumps(Boundary),
            Tags = tagSet,
            Description = "sim2real permissions boundary",
        })).Policy.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = boundaryArn }), "NoSuchEntity"));

        var full = FidelityContext.UniqueName("sim2real-lr-full-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = full,
            Path = path,
            AssumeRolePolicyDocument = Dumps(Trust),
            Description = "role whose list and get views are compared",
            MaxSessionDuration = 7200,
            PermissionsBoundary = boundaryArn,
            Tags = tagSet,
        });
        ctx.OnCleanup(Teardown(() => DeleteRole(iam, full), "NoSuchEntity"));

        var bare = FidelityContext.UniqueName("sim2real-lr-bare-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = bare, Path = path, AssumeRolePolicyDocument = Dumps(Trust), Tags = tagSet });
        ctx.OnCleanup(Teardown(() => DeleteRole(iam, bare), "NoSuchEntity"));

        var items = await Listed(iam, path, new HashSet<string> { full, bare });
        Ensure(
            items.Keys.ToHashSet().SetEquals([full, bare]),
            $"ListRoles under the check's own path returned {Py.Repr(items.Keys.Order(StringComparer.Ordinal).ToList())}, expected its two roles");

        var got = new Dictionary<string, Role>();
        foreach (var name in new[] { full, bare })
        {
            got[name] = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = name })).Role;
        }

        foreach (var name in new[] { full, bare })
        {
            var item = items[name];
            var role = got[name];

            foreach (var member in new[] { Shared.Item1, Shared.Item2, Shared.Item3, Shared.Item4, Shared.Item5, Shared.Item6, Shared.Item7 })
            {
                Ensure(Member(item, member) is not null, $"ListRoles item for {Py.Repr(name)} lacks {Py.Repr(member)}: {Py.Repr(item)}");
                Ensure(
                    Py.Equal(Member(item, member), Member(role, member)),
                    $"{member} differs for {Py.Repr(name)}: ListRoles {Py.Repr(Member(item, member))}, GetRole {Py.Repr(Member(role, member))}");
            }

            Ensure(
                item.MaxSigninSessionDuration is not null && role.MaxSigninSessionDuration is not null,
                $"MaxSigninSessionDuration missing for {Py.Repr(name)}: ListRoles {Py.Repr(item.MaxSigninSessionDuration)}, GetRole {Py.Repr(role.MaxSigninSessionDuration)}");

            foreach (var member in new[] { "Description", "MaxSigninSessionDuration" })
            {
                Ensure(
                    Py.Equal(Member(item, member), Member(role, member)),
                    $"{member} differs for {Py.Repr(name)}: ListRoles {Py.Repr(Member(item, member))}, GetRole {Py.Repr(Member(role, member))}");
            }

            Ensure(role.RoleLastUsed is not null, $"GetRole for {Py.Repr(name)} returned RoleLastUsed {Py.Repr(role.RoleLastUsed)}, not a structure");
            var leaked = new[] { ListOmits.Item1, ListOmits.Item2, ListOmits.Item3 }.Where(m => Member(item, m) is not null).ToList();
            Ensure(leaked.Count == 0, $"ListRoles item for {Py.Repr(name)} carries {Py.Repr(leaked)}, which it omits");
        }

        var fItem = items[full];
        var fRole = got[full];
        var bRole = got[bare];
        Ensure(
            fItem.Arn == $"arn:aws:iam::{ctx.Account}:role{path}{full}",
            $"the role's ARN is {Py.Repr(fItem.Arn)}, not the account, path and name it was created with");
        Ensure(fItem.Path == path, $"the role's Path is {Py.Repr(fItem.Path)}, expected {Py.Repr(path)}");
        Ensure(
            Py.Equal(Document(fItem.AssumeRolePolicyDocument), Trust),
            $"the listed trust policy is {Py.Repr(Document(fItem.AssumeRolePolicyDocument))}, not the one sent");
        Ensure(fItem.MaxSessionDuration == 7200, $"the listed MaxSessionDuration is {Py.Repr(fItem.MaxSessionDuration)}, expected 7200");
        Ensure(fItem.Description == "role whose list and get views are compared", $"the listed Description is {Py.Repr(fItem.Description)}");
        Ensure(
            items[bare].MaxSessionDuration == 3600,
            $"a role created without MaxSessionDuration lists {Py.Repr(items[bare].MaxSessionDuration)}, expected the 3600 default");
        Ensure(bRole.Description is null, $"a role created without a description reads back {Py.Repr(bRole.Description)}");
        Ensure(items[full].RoleId != items[bare].RoleId, "two roles share one RoleId");
        Ensure(
            Py.Equal(
                fRole.PermissionsBoundary,
                new AttachedPermissionsBoundary { PermissionsBoundaryType = "Policy", PermissionsBoundaryArn = boundaryArn }),
            $"GetRole PermissionsBoundary is {Py.Repr(fRole.PermissionsBoundary)}");
        Ensure(Py.Equal((fRole.Tags ?? []), tagSet), $"GetRole Tags are {Py.Repr((fRole.Tags ?? []))}, expected {Py.Repr(tagSet)}");
    }

    private static async Task DeleteRole(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            await iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = name });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
    }

    /// <summary>
    /// ListRoles items under `path`, polled until every name in `names` is listed.
    /// </summary>
    private static async Task<Dictionary<string, Role>> Listed(AmazonIdentityManagementServiceClient iam, string path, HashSet<string> names)
    {
        var items = new Dictionary<string, Role>();

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            var pages = iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = path }).Responses;

            var items2 = new Dictionary<string, Role>();
            await foreach (var page in pages)
            {
                foreach (var r in (page.Roles ?? []))
                {
                    items2[r.RoleName] = r;
                }
            }

            items = items2;

            if (names.IsSubsetOf(items.Keys.ToHashSet()))
            {
                return items;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0, 0.5 * (attempt + 1))));
        }

        throw Fail(
            $"ListRoles under the check's path listed {Py.Repr(items.Keys.Order(StringComparer.Ordinal).ToList())}, never all of {Py.Repr(names.Order(StringComparer.Ordinal).ToList())}");
    }
}
