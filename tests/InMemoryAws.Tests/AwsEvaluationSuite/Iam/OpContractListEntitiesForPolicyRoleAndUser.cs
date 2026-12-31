// Translated from behavioral/iam/check_op_contract_list_entities_for_policy_role_and_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-listEntitiesForPolicy-role-and-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListEntitiesForPolicyRoleAndUser
{
    private const string Check = "op-contract-listEntitiesForPolicy-role-and-user";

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
    private static readonly string PolicyDoc = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Deny", ["Action"] = "s3:DeleteBucket", ["Resource"] = "*" }),
    });

    /// <summary>
    /// ListEntitiesForPolicy lists exactly the attached role and user and no groups; a well-formed but
    /// unknown PolicyArn is rejected with NoSuchEntity and the exact message. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_ListEntitiesForPolicy.html
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-listEntitiesForPolicy-role-and-user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var policyName = FidelityContext.UniqueName("sim2real-batch09-policy-");
        var policyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = PolicyDoc,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));

        var roleName = FidelityContext.UniqueName("sim2real-batch09-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = TrustPolicy,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArn });
        ctx.OnCleanup(() => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = policyArn }));

        var userName = FidelityContext.UniqueName("sim2real-batch09-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName, Tags = [new Tag { Key = "sim2real", Value = Check }] });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));
        await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = userName, PolicyArn = policyArn });
        ctx.OnCleanup(() => iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = userName, PolicyArn = policyArn }));

        var resp = await iam.ListEntitiesForPolicyAsync(new ListEntitiesForPolicyRequest { PolicyArn = policyArn });
        HashSet<string> roleNames = (resp.PolicyRoles ?? []).Select(r => r.RoleName).ToHashSet();
        HashSet<string> userNames = (resp.PolicyUsers ?? []).Select(u => u.UserName).ToHashSet();
        Ensure(roleNames.SetEquals([roleName]), $"expected only {roleName}, got {Py.Repr(roleNames)}");
        Ensure(userNames.SetEquals([userName]), $"expected only {userName}, got {Py.Repr(userNames)}");
        Ensure(Py.Equal((resp.PolicyGroups ?? []), Array.Empty<object>()), $"expected no attached groups, got {Py.Repr((resp.PolicyGroups ?? []))}");

        var bogusArn = Py.RSplit(policyArn, "/", 1)[0] + "/does-not-exist-" + FidelityContext.UniqueName("");
        var (code, message) = await Error(() => iam.ListEntitiesForPolicyAsync(new ListEntitiesForPolicyRequest { PolicyArn = bogusArn }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"Policy {bogusArn} does not exist or is not attachable.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    /// <summary>
    /// (code, message) of the ClientError fn raises; a success raises AssertionError.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
