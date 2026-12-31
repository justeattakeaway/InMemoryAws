// Translated from behavioral/iam/check_put_get_user_inline_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.put-get-user-inline-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutGetUserInlinePolicy
{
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
    /// PutUserPolicy -&gt; GetUserPolicy returns the document.
    /// </summary>
    [Test]
    [DisplayName("iam.put-get-user-inline-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        var polName = "sim2real-behav-user-inline";
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = polName, PolicyDocument = MinimalPolicyDocument });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = polName }));
        var resp = await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = user, PolicyName = polName });
        Ensure(resp.PolicyName == polName, "resp['PolicyName'] == pol_name");
        Ensure(resp.UserName == user, "resp['UserName'] == user");
        Ensure(
            Py.Equal(Document(resp.PolicyDocument), JsonNode.Parse(MinimalPolicyDocument)),
            $"expected the exact document put, got {Py.Repr(Document(resp.PolicyDocument))}");
    }
}
