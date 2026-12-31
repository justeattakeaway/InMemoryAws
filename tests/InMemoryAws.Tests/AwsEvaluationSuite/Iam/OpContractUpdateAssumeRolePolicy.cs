// Translated from behavioral/iam/check_op_contract_update_assume_role_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-updateAssumeRolePolicy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractUpdateAssumeRolePolicy
{
    private static readonly JsonNode? InitialTrust = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    };

    private static readonly JsonNode? UpdatedTrust = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    };

    /// <summary>
    /// UpdateAssumeRolePolicy: the trust document GetRole returns reflects the update exactly, and a
    /// syntactically invalid document is rejected.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-updateAssumeRolePolicy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-uarp-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(InitialTrust) });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        JsonNode? before = Document((await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.AssumeRolePolicyDocument);
        Ensure(
            Py.Equal(before!["Statement"]![0]!["Principal"]!["Service"], "ec2.amazonaws.com"),
            $"expected the just-created trust document to name ec2.amazonaws.com, got {Py.Str(before)}");

        // Success path: replace the trust document entirely
        await iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest { RoleName = roleName, PolicyDocument = Dumps(UpdatedTrust) });
        JsonNode? after = Document((await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.AssumeRolePolicyDocument);
        Ensure(
            Py.Equal(after!["Statement"]![0]!["Principal"]!["Service"], "lambda.amazonaws.com"),
            $"trust policy did not update, got {Py.Str(after)}");

        // Error boundary: malformed JSON policy document -> MalformedPolicyDocumentException
        var (code, message) = await Error(() => iam.UpdateAssumeRolePolicyAsync(new UpdateAssumeRolePolicyRequest
        {
            RoleName = roleName,
            PolicyDocument = "{not-valid-json",
        }));
        Ensure(code == "MalformedPolicyDocument", $"expected MalformedPolicyDocument for invalid JSON, got {code}");
        var expected = "This policy contains invalid Json";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // The document must remain unchanged after the rejected update
        JsonNode? still = Document((await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.AssumeRolePolicyDocument);
        Ensure(
            Py.Equal(still!["Statement"]![0]!["Principal"]!["Service"], "lambda.amazonaws.com"),
            $"rejected update must not change the existing trust document, got {Py.Str(still)}");
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises, because an emulator
    /// ACCEPTING input real AWS refuses is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects this call, but it SUCCEEDED and returned {Py.Repr(result)}");
}
