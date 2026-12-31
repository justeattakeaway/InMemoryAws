// Translated from behavioral/iam/check_op_contract_delete_role_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-deleteRolePolicy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDeleteRolePolicy
{
    private const string Check = "op-contract-deleteRolePolicy";

    private static readonly JsonNode? TrustPolicy = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    };
    private static readonly JsonNode? InlineDoc = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    };

    /// <summary>
    /// DeleteRolePolicy removes the inline policy; NoSuchEntity on an unknown policy name.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-deleteRolePolicy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var roleName = FidelityContext.UniqueName("sim2real-behav-role-rp-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(TrustPolicy),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var policyName = "inline-policy";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = policyName, PolicyDocument = Dumps(InlineDoc) });
        var names = ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []);
        Ensure(names.Contains(policyName), $"expected {Py.Repr(policyName)} in {Py.Repr(names)} after put_role_policy");

        // success path
        var resp = await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName });
        var status = (int)resp.HttpStatusCode;
        Ensure(status == 200, $"expected HTTP 200 from DeleteRolePolicy, got {status}");
        names = ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []);
        Ensure(!names.Contains(policyName), $"expected {Py.Repr(policyName)} gone from {Py.Repr(names)} after delete");
        var (code, codeMsg) = await ClientError(() => iam.GetRolePolicyAsync(new GetRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = policyName,
        }));
        Ensure(code == "NoSuchEntity", $"expected policy gone, got {code}");
        Ensure(codeMsg == $"The role policy with name {policyName} cannot be found.", $"unexpected error message {Py.Repr(codeMsg)}");

        // error boundary: deleting an unknown policy name on an existing role
        var (code2, code2Msg) = await ClientError(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "never-existed",
        }));
        Ensure(code2 == "NoSuchEntity", $"expected NoSuchEntity, got {code2}");
        Ensure(code2Msg == "The role policy with name never-existed cannot be found.", $"unexpected error message {Py.Repr(code2Msg)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
