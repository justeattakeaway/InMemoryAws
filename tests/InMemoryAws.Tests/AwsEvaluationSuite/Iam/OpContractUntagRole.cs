// Translated from behavioral/iam/check_op_contract_untag_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-untag-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractUntagRole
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
    /// UntagRole removes only the named keys, leaves siblings intact, and is a no-op for an absent key; a
    /// missing role is NoSuchEntity with the exact message.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-untag-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = TrustDoc });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        await iam.TagRoleAsync(new TagRoleRequest
        {
            RoleName = roleName,
            Tags = [new Tag { Key = "A", Value = "1" }, new Tag { Key = "B", Value = "2" }],
        });

        await iam.UntagRoleAsync(new UntagRoleRequest { RoleName = roleName, TagKeys = ["A"] });
        var remaining = ((await iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = roleName })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            Py.Equal(remaining, new Dictionary<string, string> { ["B"] = "2" }),
            $"expected only sibling tag B=2 to remain, got {Py.Repr(remaining)}");

        // Removing an already-absent key is idempotent, not an error.
        await iam.UntagRoleAsync(new UntagRoleRequest { RoleName = roleName, TagKeys = ["A"] });
        var remaining2 = ((await iam.ListRoleTagsAsync(new ListRoleTagsRequest { RoleName = roleName })).Tags ?? []).ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            Py.Equal(remaining2, new Dictionary<string, string> { ["B"] = "2" }),
            $"expected re-removing absent key A to be a no-op, got {Py.Repr(remaining2)}");

        // Error boundary: the target role does not exist.
        var ghost = FidelityContext.UniqueName("sim2real-ghost-role-");
        var (code, message) = await Error(() => iam.UntagRoleAsync(new UntagRoleRequest { RoleName = ghost, TagKeys = ["A"] }));
        // Real IAM's wire error code for this shape has no "Exception" suffix.
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The role with name {ghost} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
