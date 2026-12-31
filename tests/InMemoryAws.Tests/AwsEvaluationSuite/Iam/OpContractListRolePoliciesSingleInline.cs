// Translated from behavioral/iam/check_op_contract_list_role_policies_single_inline.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-listRolePolicies-single-inline</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListRolePoliciesSingleInline
{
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
    private static readonly string InlineDoc = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Deny", ["Action"] = "s3:DeleteBucket", ["Resource"] = "*" }),
    });

    /// <summary>
    /// Success path lists exactly the inline policy names put on the role; a missing role yields
    /// NoSuchEntityException.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-listRolePolicies-single-inline")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-batch09-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = TrustPolicy });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var inlineName = "sim2real-batch09-inline";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = inlineName, PolicyDocument = InlineDoc });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = inlineName }));

        var resp = await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName });
        Ensure((resp.PolicyNames ?? []).SequenceEqual([inlineName]), $"expected exactly [{inlineName}], got {Py.Repr((resp.PolicyNames ?? []))}");
        Ensure(resp.IsTruncated!.Value == false, "resp['IsTruncated'] is False");

        // Error boundary: RoleName that does not exist.
        var bogusRole = FidelityContext.UniqueName("sim2real-batch09-missing-role-");
        var (code, message) = await Error(() => iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = bogusRole }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The role with name {bogusRole} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// (code, message) of the ClientError fn raises; a success raises AssertionError.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
