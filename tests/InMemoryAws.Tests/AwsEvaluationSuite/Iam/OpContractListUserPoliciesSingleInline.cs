// Translated from behavioral/iam/check_op_contract_list_user_policies_single_inline.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-listUserPolicies-single-inline</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListUserPoliciesSingleInline
{
    private const string Check = "op-contract-listUserPolicies-single-inline";

    private static readonly string InlineDoc = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Deny", ["Action"] = "s3:DeleteBucket", ["Resource"] = "*" }),
    });

    /// <summary>
    /// Success path lists exactly the inline policy names put on the user; a missing user yields
    /// NoSuchEntityException.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-listUserPolicies-single-inline")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var userName = FidelityContext.UniqueName("sim2real-batch09-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));

        var inlineName = "sim2real-batch09-inline";
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = userName, PolicyName = inlineName, PolicyDocument = InlineDoc });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = inlineName }));

        var resp = await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = userName });
        Ensure((resp.PolicyNames ?? []).SequenceEqual([inlineName]), $"expected exactly [{inlineName}], got {Py.Repr((resp.PolicyNames ?? []))}");
        Ensure(resp.IsTruncated!.Value == false, "resp['IsTruncated'] is False");

        // Error boundary: UserName that does not exist.
        var bogusUser = FidelityContext.UniqueName("sim2real-batch09-missing-user-");
        var (code, message) = await Error(() => iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = bogusUser }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The user with name {bogusUser} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// Call fn(); return its botocore (code, message). An unexpected SUCCESS raises, because an emulator
    /// ACCEPTING input real AWS refuses is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS rejects this call, but it SUCCEEDED and returned {Py.Repr(result)}");
}
