// Translated from behavioral/iam/check_op_contract_put_user_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-put-user-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractPutUserPolicy
{
    private const string Check = "op-contract-put-user-policy";

    /// <summary>
    /// PutUserPolicy writes/overwrites an inline policy on a user; a nonexistent user is rejected.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-put-user-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var policyName = "sim2real-inline-policy";
        JsonNode? docV1 = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = "arn:aws:sqs:*:*:example-queue",
            }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = policyName, PolicyDocument = Dumps(docV1) });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = policyName }));

        var got = await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = userName, PolicyName = policyName });
        JsonNode? stmt = Document(got.PolicyDocument)!["Statement"]![0];
        Ensure(Py.Equal(stmt!["Effect"], "Allow"), $"expected Effect=Allow from the v1 document, got {Py.Repr(stmt)}");
        Ensure(Py.Equal(stmt!["Action"], "sqs:SendMessage"), $"expected Action=sqs:SendMessage from the v1 document, got {Py.Repr(stmt)}");

        // Overwrite in place: same PolicyName, different document.
        JsonNode? docV2 = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Deny",
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = "arn:aws:sqs:*:*:example-queue",
            }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = policyName, PolicyDocument = Dumps(docV2) });
        var got2 = await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = userName, PolicyName = policyName });
        JsonNode? effect2 = Document(got2.PolicyDocument)!["Statement"]![0]!["Effect"];
        Ensure(Py.Equal(effect2, "Deny"), $"expected the v2 write to replace v1 in place (Effect=Deny), got {Py.Repr(effect2)}");
        var policyNames = ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = userName })).PolicyNames ?? []);
        Ensure(policyNames.SequenceEqual([policyName]), $"expected exactly one inline policy {Py.Repr(policyName)}, got {Py.Repr(policyNames)}");

        // Error boundary: the target user does not exist.
        var ghostUser = FidelityContext.UniqueName("sim2real-ghost-user-");
        var (code, message) = await ErrorCode(() => iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = ghostUser,
            PolicyName = "whatever",
            PolicyDocument = Dumps(docV1),
        }));
        // Real IAM's wire error code for this shape has no "Exception" suffix.
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The user with name {ghostUser} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return its (error code, error message). An unexpected SUCCESS raises: a target accepting
    /// what real AWS refuses must not read as a mere code mismatch.
    /// </summary>
    private static Task<(string Code, string Message)> ErrorCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
