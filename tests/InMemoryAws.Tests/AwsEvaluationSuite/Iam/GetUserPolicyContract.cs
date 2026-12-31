// Translated from behavioral/iam/check_get_user_policy_contract.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.get-user-policy-contract</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetUserPolicyContract
{
    private const string Check = "get-user-policy-contract";

    /// <summary>
    /// GetUserPolicy: success-path document round-trip + NoSuchEntity boundary.
    /// </summary>
    [Test]
    [DisplayName("iam.get-user-policy-contract")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var userName = FidelityContext.UniqueName("sim2real-gup-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real-check", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var policyName = "sim2real-inline-policy";
        JsonNode? policyDoc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = "*" }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = policyName, PolicyDocument = Dumps(policyDoc) });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = policyName }));

        var resp = await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = userName, PolicyName = policyName });
        Ensure(resp.UserName == userName, $"expected UserName {Py.Repr(userName)}, got {Py.Repr(resp.UserName)}");
        Ensure(resp.PolicyName == policyName, $"expected PolicyName {Py.Repr(policyName)}, got {Py.Repr(resp.PolicyName)}");
        Ensure(
            Py.Equal(Document(resp.PolicyDocument)!["Statement"]![0]!["Action"], "s3:GetObject"),
            $"expected Action s3:GetObject, got {Py.Repr(Document(resp.PolicyDocument)!["Statement"]![0]!["Action"])}");

        var missing = "does-not-exist";
        var (code, message) = await Error(() => iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = userName, PolicyName = missing }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for missing inline policy, got {code}: {Py.Repr(message)}");
        var expected = $"The user policy with name {missing} cannot be found.";
        Ensure(message == expected, $"NoSuchEntity message: expected {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// (code, message) of the ClientError fn() raises; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");
}
