// Translated from behavioral/iam/check_list_roles_includes_created.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-roles-includes-created</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListRolesIncludesCreated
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

    private const string Check = "list-roles-includes-created";

    /// <summary>
    /// ListRoles includes a role we just created, and stops including it once deleted.
    /// </summary>
    [Test]
    [DisplayName("iam.list-roles-includes-created")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var name = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            Path = "/",
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => Ignore(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));

        Ensure(await InListRoles(iam, name), $"Role {name} not found in ListRoles after creation");

        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
        var (code, message) = await ErrorCode(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = name }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for deleted role {name}, got {code}");
        var expectedMessage = $"The role with name {name} cannot be found.";
        Ensure(
            message == expectedMessage,
            $"GetRole on the deleted role must carry AWS's exact message {Py.Repr(expectedMessage)}; got {Py.Repr(message)}");
        Ensure(!(await InListRoles(iam, name)), $"Role {name} still present in ListRoles after delete");
    }

    private static async Task<bool> InListRoles(AmazonIdentityManagementServiceClient iam, string name)
    {
        var paginator = iam;

        var found = new List<bool>();
        await foreach (var page in paginator.Paginators.ListRoles(new ListRolesRequest()).Responses)
        {
            foreach (var role in (page.Roles ?? []))
            {
                found.Add(role.RoleName == name);
            }
        }

        return found.Any(x => x);
    }

    /// <summary>
    /// `(code, message)` of a call real AWS refuses; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> ErrorCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it succeeded and returned {Py.Repr(result)}");
}
