// Translated from behavioral/iam/check_cli_iam_role_lifecycle.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.cli-iam-role-lifecycle</summary>
[Category("AwsEvaluationSuite")]
public sealed class CliIamRoleLifecycle
{
    // A field, not a literal: the SDK's analyzer misreads the pattern a path must match.
    private static readonly string RolePath = "/sim2real/";

    /// <summary>
    /// IAM create-role -&gt; get-role -&gt; list-roles -&gt; delete-role via CLI, with the delete proven
    /// gone (independent read + list) and unusable (a mutation on the dead role).
    /// </summary>
    [Test]
    [DisplayName("iam.cli-iam-role-lifecycle")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("cli-role-");
        var trust = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = trust,
            Path = RolePath,
            Tags = [new Tag { Key = "sim2real-behav", Value = "cli-iam-role-lifecycle" }],
        });
        ctx.OnCleanup(() => DeleteRole(ctx, roleName));

        var result = await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
        Ensure(result.Role.RoleName == roleName, $"expected RoleName {Py.Repr(roleName)}, got {Py.Repr(result.Role.RoleName)}");
        Ensure(result.Role.Path == "/sim2real/", $"expected Path '/sim2real/', got {Py.Repr(result.Role.Path)}");

        var namesBefore = await ListRoleNames(iam);
        Ensure(namesBefore.Contains(roleName), $"expected {Py.Repr(roleName)} in list-roles --path-prefix /sim2real/, got {Py.Repr(namesBefore)}");

        await DeleteRole(ctx, roleName);

        var code = await ErrorCode(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName }), "expected get-role to fail, but it succeeded");
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity after delete, got {Py.Repr(code)}");

        var namesAfter = await ListRoleNames(iam);
        Ensure(!namesAfter.Contains(roleName), $"expected {Py.Repr(roleName)} absent from list-roles after delete, got {Py.Repr(namesAfter)}");

        var tagCode = await ErrorCode(
            () => iam.TagRoleAsync(new TagRoleRequest { RoleName = roleName, Tags = [new Tag { Key = "post-delete", Value = "probe" }] }),
            "expected tag-role to fail, but it succeeded");
        Ensure(tagCode == "NoSuchEntity", $"expected NoSuchEntity tagging a deleted role, got {Py.Repr(tagCode)}");
    }

    /// <summary>
    /// IAM roles need every attached + inline policy removed before deletion. Idempotent — safe to call
    /// once explicitly mid-check and again from ctx.on_cleanup.
    /// </summary>
    private static async Task DeleteRole(FidelityContext ctx, string roleName)
    {
        var iam = ctx.Iam;

        try
        {
            foreach (var p in ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = roleName })).AttachedPolicies ?? []))
            {
                await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = p.PolicyArn });
            }

            foreach (var pname in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []))
            {
                await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
            }

            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }
        catch (AmazonServiceException e)
        {
            if (e.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// The names on every page of <c>list-roles --path-prefix /sim2real/</c>, which the CLI pages through.
    /// </summary>
    private static async Task<HashSet<string>> ListRoleNames(AmazonIdentityManagementServiceClient iam)
    {
        var names = new HashSet<string>();
        await foreach (var role in iam.Paginators.ListRoles(new ListRolesRequest { PathPrefix = "/sim2real/" }).Roles)
        {
            names.Add(role.RoleName);
        }

        return names;
    }
}
