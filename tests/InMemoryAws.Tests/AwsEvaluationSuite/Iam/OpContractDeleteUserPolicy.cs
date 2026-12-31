// Translated from behavioral/iam/check_op_contract_delete_user_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-deleteUserPolicy</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDeleteUserPolicy
{
    private static readonly JsonNode? InlineDoc = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListBucket", ["Resource"] = "*" }),
    };

    /// <summary>
    /// DeleteUserPolicy removes the inline policy; NoSuchEntity on an unknown policy name.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-deleteUserPolicy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var userName = FidelityContext.UniqueName("sim2real-behav-user-up-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        var policyName = "inline-policy";

        async Task Cleanup()
        {
            try
            {
                await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = policyName });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }

            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName });
        }

        ctx.OnCleanup(Cleanup);

        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = policyName, PolicyDocument = Dumps(InlineDoc) });
        Ensure(
            ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = userName })).PolicyNames ?? []).Contains(policyName),
            "policy_name in iam.list_user_policies(UserName=user_name)['PolicyNames']");

        // success path
        var resp = await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = policyName });
        Ensure((int)resp.HttpStatusCode == 200, "resp['ResponseMetadata']['HTTPStatusCode'] == 200");
        Ensure(
            !((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = userName })).PolicyNames ?? []).Contains(policyName),
            "policy_name not in iam.list_user_policies(UserName=user_name)['PolicyNames']");
        var (code, codeMsg) = await ClientError(() => iam.GetUserPolicyAsync(new GetUserPolicyRequest
        {
            UserName = userName,
            PolicyName = policyName,
        }));
        Ensure(code == "NoSuchEntity", $"expected policy gone, got {code}");
        Ensure(codeMsg == $"The user policy with name {policyName} cannot be found.", $"unexpected error message {Py.Repr(codeMsg)}");

        // error boundary: deleting the policy a second time proves it stays gone, not just that an
        // always-unknown literal is rejected
        var (code2, code2Msg) = await ClientError(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest
        {
            UserName = userName,
            PolicyName = policyName,
        }));
        Ensure(code2 == "NoSuchEntity", $"expected NoSuchEntity on double-delete, got {code2}");
        Ensure(code2Msg == $"The user policy with name {policyName} cannot be found.", $"unexpected error message {Py.Repr(code2Msg)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
