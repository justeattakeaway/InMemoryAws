// Translated from behavioral/iam/check_list_user_inline_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-user-inline-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListUserInlinePolicies
{
    private const string Check = "list-user-inline-policies";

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
    /// ListUserPolicies returns exactly the inline policy names put on a user; a nonexistent user is
    /// rejected with NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.list-user-inline-policies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var user = FidelityContext.UniqueName("sim2real-behav-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/", Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        var polName = "sim2real-behav-user-inline-list";
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = polName, PolicyDocument = MinimalPolicyDocument });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = polName }));
        var resp = await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user });
        Ensure((resp.PolicyNames ?? []).SequenceEqual([polName]), $"expected exactly [{polName}], got {Py.Repr((resp.PolicyNames ?? []))}");

        var bogusUser = FidelityContext.UniqueName("sim2real-behav-nonexistent-user-");

        try
        {
            await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = bogusUser });
            throw Fail($"expected NoSuchEntity for nonexistent user {bogusUser}, call succeeded");
        }
        catch (AmazonServiceException exc)
        {
            var code = exc.ErrorCode;
            Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
            var message = exc.Message;
            var expectedMessage = $"The user with name {bogusUser} cannot be found.";
            Ensure(message == expectedMessage, $"expected AWS's exact message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");
        }
    }
}
