// Translated from behavioral/iam/check_get_role_policy_contract.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.get-role-policy-contract</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetRolePolicyContract
{
    /// <summary>
    /// GetRolePolicy: success-path document round-trip + NoSuchEntity boundary.
    /// </summary>
    [Test]
    [DisplayName("iam.get-role-policy-contract")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var roleName = FidelityContext.UniqueName("sim2real-grp-role-");
        var trustPolicy = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = trustPolicy });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var policyName = "sim2real-inline-policy";
        JsonNode? policyDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = roleName, PolicyName = policyName, PolicyDocument = Dumps(policyDoc) });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = policyName }));

        var resp = await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = roleName, PolicyName = policyName });
        Ensure(resp.RoleName == roleName, $"expected RoleName {Py.Repr(roleName)}, got {Py.Repr(resp.RoleName)}");
        Ensure(resp.PolicyName == policyName, $"expected PolicyName {Py.Repr(policyName)}, got {Py.Repr(resp.PolicyName)}");
        JsonNode? gotAction = Document(resp.PolicyDocument)!["Statement"]![0]!["Action"];
        Ensure(Py.Equal(gotAction, "s3:ListBucket"), $"expected Action s3:ListBucket, got {Py.Repr(gotAction)}");

        var (code, message) = await Error(() => iam.GetRolePolicyAsync(new GetRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = "does-not-exist",
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for missing inline policy, got {code}");
        var expected = "The role policy with name does-not-exist cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return (Error.Code, Error.Message) of the ClientError it raises, else raise.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects this call, but it SUCCEEDED and returned {Py.Repr(result)}");
}
