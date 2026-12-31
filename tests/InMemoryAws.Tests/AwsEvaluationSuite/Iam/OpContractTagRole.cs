// Translated from behavioral/iam/check_op_contract_tag_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-tag-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractTagRole
{
    private static readonly string TrustDoc = Dumps(new JsonObject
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
    /// TagRole adds tags and overwrites an existing key's value in place (no duplicate keys).
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-tag-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = TrustDoc });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        await iam.TagRoleAsync(new TagRoleRequest { RoleName = roleName, Tags = [new Tag { Key = "Env", Value = "test" }] });
        var tags1 = ((await iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = roleName })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(tags1.GetValueOrDefault("Env") == "test", $"expected Env=test, got {Py.Repr(tags1)}");

        // Re-tagging the same key overwrites the value; it must not create a duplicate entry.
        await iam.TagRoleAsync(new TagRoleRequest { RoleName = roleName, Tags = [new Tag { Key = "Env", Value = "prod" }] });
        var tags2 = ((await iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = roleName })).Tags ?? []);
        var envEntries = tags2.Where(t => t.Key == "Env").ToList();
        Ensure(envEntries.Count == 1, $"expected exactly one Env tag, got {Py.Repr(envEntries)}");
        Ensure(envEntries[0].Value == "prod", $"expected Env=prod, got {Py.Repr(envEntries[0])}");

        // Error boundary: the target role does not exist.
        var ghost = FidelityContext.UniqueName("sim2real-ghost-role-");
        var (code, message) = await Error(() => iam.TagRoleAsync(new TagRoleRequest
        {
            RoleName = ghost,
            Tags = [new Tag { Key = "Env", Value = "test" }],
        }));
        // Real IAM's wire error code for this shape has no "Exception" suffix.
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The role with name {ghost} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return the (code, message) of the ClientError it raises. A success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
