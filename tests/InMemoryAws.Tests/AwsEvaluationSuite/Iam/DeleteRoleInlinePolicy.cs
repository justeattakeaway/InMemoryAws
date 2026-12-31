// Translated from behavioral/iam/check_delete_role_inline_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-role-inline-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteRoleInlinePolicy
{
    private static readonly string MinimalTrustPolicy = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private const string Check = "delete-role-inline-policy";

    private static readonly string MinimalPolicyDocument = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Action"] = "iam:GetUser",
            ["Resource"] = "arn:aws:iam::*:user/sim2real-behav-*",
        }),
    });

    /// <summary>
    /// DeleteRolePolicy removes the inline policy: an independent read confirms it was there, then that it
    /// is gone with the specific not-found code, and a further delete of the same now-gone name fails the
    /// identical way.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-role-inline-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        List<Tag> resourceTags = [new Tag { Key = "sim2real-behav-check", Value = Check }];
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            Path = "/",
            Tags = resourceTags,
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        var polName = "sim2real-behav-inline-del";
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = role, PolicyName = polName, PolicyDocument = MinimalPolicyDocument });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = polName }),
            "NoSuchEntity"));

        var listedBefore = ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = role })).PolicyNames ?? []);
        Ensure(listedBefore.Contains(polName), $"expected {polName} present before delete, got {Py.Repr(listedBefore)}");
        JsonNode? docBefore = Document((await iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = role, PolicyName = polName })).PolicyDocument);
        Ensure(Py.Equal(docBefore, JsonNode.Parse(MinimalPolicyDocument)), $"expected the put document back, got {Py.Str(docBefore)}");

        await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = role, PolicyName = polName });

        var listedAfter = ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = role })).PolicyNames ?? []);
        Ensure(!listedAfter.Contains(polName), $"expected {polName} absent after delete, got {Py.Repr(listedAfter)}");
        var (code, codeMsg) = await ClientError(() => iam.GetRolePolicyAsync(new GetRolePolicyRequest { RoleName = role, PolicyName = polName }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity reading the deleted policy, got {code}");
        Ensure(codeMsg == $"The role policy with name {polName} cannot be found.", $"unexpected error message {Py.Repr(codeMsg)}");
        var (code2, code2Msg) = await ClientError(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest
        {
            RoleName = role,
            PolicyName = polName,
        }));
        Ensure(code2 == "NoSuchEntity", $"expected NoSuchEntity deleting the already-deleted policy, got {code2}");
        Ensure(code2Msg == $"The role policy with name {polName} cannot be found.", $"unexpected error message {Py.Repr(code2Msg)}");
    }

    /// <summary>
    /// Call fn(); return its botocore error (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> ClientError<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
