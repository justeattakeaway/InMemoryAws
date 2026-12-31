// Translated from behavioral/iam/check_op_contract_list_roles.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-list-roles</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListRoles
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly string RefusedPathPrefix = "badpath";

    /// <summary>
    /// ListRoles(PathPrefix=...) scopes results to a freshly created role's unique path; malformed
    /// PathPrefix -&gt; ValidationError.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-list-roles")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var rolePath = $"/{FidelityContext.UniqueName("sim2real-behav-path-")}/";
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            Path = rolePath,
            AssumeRolePolicyDocument = TrustDoc(),
        })).Role;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var roles = await ListAll(iam, rolePath);
        Ensure(roles.Count == 1, $"expected exactly 1 role under {rolePath}, got {Py.Repr(roles)}");
        Ensure(roles[0].RoleName == roleName, $"expected RoleName {Py.Repr(roleName)}, got {Py.Repr(roles[0].RoleName)}");
        Ensure(roles[0].Path == rolePath, $"expected Path {Py.Repr(rolePath)}, got {Py.Repr(roles[0].Path)}");
        Ensure(roles[0].Arn == created.Arn, $"expected Arn {Py.Repr(created.Arn)}, got {Py.Repr(roles[0].Arn)}");

        var (code, message) = await Error(() => iam.ListRolesAsync(new ListRolesRequest { PathPrefix = RefusedPathPrefix }));
        Ensure(code == "ValidationError", $"expected ValidationError, got {code}");
        var expected = "The specified value for pathPrefix is invalid. It must begin with the / character and contain only alphanumeric characters and/or / characters.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    private static string TrustDoc()
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
    }

    private static async Task<List<Role>> ListAll(AmazonIdentityManagementServiceClient iam, string pathPrefix)
    {
        List<Role> items = [];
        string? marker = null;

        while (true)
        {
            var resp = !string.IsNullOrEmpty(marker) ? await iam.ListRolesAsync(new ListRolesRequest { PathPrefix = pathPrefix, Marker = marker }) : await iam.ListRolesAsync(new ListRolesRequest { PathPrefix = pathPrefix });
            items.AddRange((resp.Roles ?? []));

            if (resp.IsTruncated != true)
            {
                break;
            }

            marker = resp.Marker;
        }

        return items;
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected this call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");
}
