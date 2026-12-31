// Translated from behavioral/iam/check_op_contract_create_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-create-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractCreateRole
{
    private const string Check = "op-contract-create-role";

    private static readonly string TrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    /// <summary>
    /// CreateRole: success-path returns a Role whose AssumeRolePolicyDocument round-trips the supplied
    /// trust policy; error boundary is MalformedPolicyDocumentException for a syntactically invalid trust
    /// document, and that rejection must leave no role behind.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-create-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        List<Tag> tagSet = [new Tag { Key = "sim2real", Value = Check }];

        var roleName = FidelityContext.UniqueName("sim2real-role-");
        var created = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = TrustPolicy,
            Tags = tagSet,
        })).Role;
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        Ensure(created.RoleName == roleName, $"expected RoleName {Py.Repr(roleName)}, got {Py.Repr(created.RoleName)}");
        Ensure(
            created.Arn.EndsWith($":role/{roleName}", StringComparison.Ordinal),
            $"expected Arn ending in :role/{roleName}, got {Py.Repr(created.Arn)}");
        JsonNode? trustDoc = Document(created.AssumeRolePolicyDocument);
        JsonNode? statement = trustDoc!["Statement"]![0];
        Ensure(
            Py.Equal(statement!["Principal"]!["Service"], "ec2.amazonaws.com"),
            $"expected trust doc Principal.Service ec2.amazonaws.com, got {Py.Repr(statement!["Principal"])}");
        Ensure(Py.Equal(statement!["Action"], "sts:AssumeRole"), $"expected trust doc Action sts:AssumeRole, got {Py.Repr(statement!["Action"])}");

        var fetched = (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role;
        Ensure(
            fetched.RoleId == created.RoleId,
            $"independent GetRole RoleId {Py.Repr(fetched.RoleId)} != CreateRole RoleId {Py.Repr(created.RoleId)}");

        var badRoleName = FidelityContext.UniqueName("sim2real-bad-role-");
        ctx.OnCleanup(() => DeleteIfPresent(iam, badRoleName));
        var (code, message) = await Error(() => iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = badRoleName,
            AssumeRolePolicyDocument = "{not valid json",
            Tags = tagSet,
        }));
        Ensure(code == "MalformedPolicyDocument", $"expected MalformedPolicyDocument, got {code}");
        var expected = "This policy contains invalid Json";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var (absentCode, absentMessage) = await Error(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = badRoleName }));
        Ensure(absentCode == "NoSuchEntity", $"a rejected CreateRole must not create the role: expected GetRole NoSuchEntity, got {absentCode}");
        expected = $"The role with name {badRoleName} cannot be found.";
        Ensure(absentMessage == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(absentMessage)}");
    }

    /// <summary>
    /// Call fn(); return its botocore (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected this call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");

    private static async Task DeleteIfPresent(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }
}
