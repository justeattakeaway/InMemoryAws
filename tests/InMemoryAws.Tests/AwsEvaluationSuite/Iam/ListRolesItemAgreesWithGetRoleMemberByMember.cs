// Translated from behavioral/iam/check_list_roles_item_agrees_with_get_role_member_by_member.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-roles-item-agrees-with-get-role-member-by-member</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListRolesItemAgreesWithGetRoleMemberByMember
{
    private const string Check = "list-roles-item-agrees-with-get-role-member-by-member";

    // Members ListRoles shares with GetRole; the documented omissions are checked separately.
    private static readonly (string, string, string, string, string, string, string, string, string) Shared = ("Arn", "AssumeRolePolicyDocument", "CreateDate", "Description", "MaxSessionDuration", "MaxSigninSessionDuration", "Path", "RoleId", "RoleName");
    private static readonly (string, string, string) ListOmits = ("PermissionsBoundary", "RoleLastUsed", "Tags");

    /// <summary>
    /// A role's ListRoles item and its GetRole answer agree on every shared member, before and after an
    /// UpdateRole, while ListRoles omits the boundary and tags that GetRole carries. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_ListRoles.html
    /// </summary>
    [Test]
    [DisplayName("iam.list-roles-item-agrees-with-get-role-member-by-member")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var seg = FidelityContext.UniqueName("sim2real-behav-lrgr");
        var path = $"/{seg}/";
        var role = $"{seg}-role";
        var boundaryName = $"{seg}-boundary";

        var boundaryArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = boundaryName,
            Path = path,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
            }),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = boundaryArn }), "NoSuchEntity"));

        var firstDescription = $"role read through two surfaces {seg}";
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            Path = path,
            AssumeRolePolicyDocument = Trust("ec2.amazonaws.com"),
            Description = firstDescription,
            MaxSessionDuration = 7200,
            MaxSigninSessionDuration = 14400,
            PermissionsBoundary = boundaryArn,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        ctx.OnCleanup(Teardown(
            () => iam.DeleteRolePermissionsBoundaryAsync(new DeleteRolePermissionsBoundaryRequest { RoleName = role }),
            "NoSuchEntity"));

        var got = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role;
        Ensure(got.Description == firstDescription, $"GetRole Description {Py.Repr(got.Description)}");
        Ensure(got.MaxSessionDuration == 7200, $"GetRole MaxSessionDuration {Py.Repr(got.MaxSessionDuration)}");
        Ensure(got.MaxSigninSessionDuration == 14400, $"GetRole MaxSigninSessionDuration {Py.Repr(got.MaxSigninSessionDuration)}, expected 14400");
        Ensure(got.Arn == $"arn:aws:iam::{ctx.Account}:role{path}{role}", $"GetRole Arn {Py.Repr(got.Arn)}");
        Ensure(
            Py.Equal(Document(got.AssumeRolePolicyDocument), JsonNode.Parse(Trust("ec2.amazonaws.com"))),
            $"GetRole trust policy {Py.Repr(Document(got.AssumeRolePolicyDocument))}");
        Ensure(got.PermissionsBoundary.PermissionsBoundaryArn == boundaryArn, $"GetRole PermissionsBoundary {Py.Repr(got.PermissionsBoundary)}");
        Ensure(
            Py.Equal((got.Tags ?? []).ToDictionary(t => t.Key, t => t.Value), new Dictionary<string, string> { ["sim2real"] = Check }),
            $"GetRole Tags {Py.Repr((got.Tags ?? []))}");

        var listed = await ListedUntil(iam, path, role, _ => true);
        Agree(listed, got, "after CreateRole");

        foreach (var member in new[] { ListOmits.Item1, ListOmits.Item2, ListOmits.Item3 })
        {
            Ensure(
                Member(listed!, member) is null,
                $"ListRoles returned {member}={Py.Repr(Member(listed!, member))}, an attribute it documents it omits");
        }

        var secondDescription = $"role description after update {seg}";
        await iam.UpdateRoleAsync(new UpdateRoleRequest { RoleName = role, Description = secondDescription, MaxSessionDuration = 10800 });
        var after = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role;
        Ensure(after.Description == secondDescription, $"GetRole Description {Py.Repr(after.Description)}");
        Ensure(after.MaxSessionDuration == 10800, $"GetRole MaxSessionDuration {Py.Repr(after.MaxSessionDuration)}, expected 10800");
        Ensure(
            after.MaxSigninSessionDuration == 14400,
            $"an update that omits MaxSigninSessionDuration changed it to {Py.Repr(after.MaxSigninSessionDuration)}");
        Ensure(after.RoleId == got.RoleId && At(after.CreateDate) == At(got.CreateDate), "UpdateRole changed the role's identity or creation date");

        var relisted = await ListedUntil(iam, path, role, r => r?.Description == secondDescription && r?.MaxSessionDuration == 10800);
        Agree(relisted, after, "after UpdateRole");
    }

    private static string Trust(string service)
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = service },
                ["Action"] = "sts:AssumeRole",
            }),
        });
    }

    private static async Task<List<Role?>> ListedUnder(AmazonIdentityManagementServiceClient iam, string prefix)
    {
        List<Role?> outValue = [];

        await foreach (var page in iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = prefix }).Responses)
        {
            outValue.AddRange((page.Roles ?? []));
        }

        return outValue;
    }

    /// <summary>
    /// The ListRoles item for `name` once `accept(item)` holds; IAM lists converge late.
    /// </summary>
    private static async Task<Role?> ListedUntil(AmazonIdentityManagementServiceClient iam, string prefix, string name, Func<Role?, bool> accept, double budgetS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + budgetS;
        Role? last = null;

        while (true)
        {
            var items = (await ListedUnder(iam, prefix)).Where(r => r!.RoleName == name).ToList();

            if (items.Count > 1)
            {
                throw Fail($"ListRoles listed the role {items.Count} times under its path");
            }

            if (items.Count > 0)
            {
                last = items[0];

                if (accept(last))
                {
                    return last;
                }
            }

            if (FidelityTime.Monotonic() > deadline)
            {
                throw Fail($"ListRoles never converged within {budgetS}s; last item {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static void Agree(Role? listed, Role got, string when)
    {
        foreach (var member in new[]
        {
            Shared.Item1,
            Shared.Item2,
            Shared.Item3,
            Shared.Item4,
            Shared.Item5,
            Shared.Item6,
            Shared.Item7,
            Shared.Item8,
            Shared.Item9,
        })
        {
            Ensure(Member(got, member) is not null, $"{when}: GetRole carried no {member}; keys {Py.Repr(got)}");
            Ensure(Member(listed!, member) is not null, $"{when}: the ListRoles item carried no {member}; keys {Py.Repr(listed)}");
            Ensure(
                Py.Equal(Member(listed!, member), Member(got, member)),
                $"{when}: {member} differs: ListRoles {Py.Repr(Member(listed!, member))}, GetRole {Py.Repr(Member(got, member))}");
        }

        Ensure(
            got.SourceRoleTemplate is null && listed!.SourceRoleTemplate is null,
            $"{when}: a role made by CreateRole carried SourceRoleTemplate: GetRole {Py.Repr(got.SourceRoleTemplate)}, ListRoles {Py.Repr(listed?.SourceRoleTemplate)}");
    }
}
