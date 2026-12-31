// Translated from behavioral/iam/check_attach_role_and_group_policy_unknown_aws_managed_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.attach-role-and-group-policy-unknown-aws-managed-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AttachRoleAndGroupPolicyUnknownAwsManagedArnRejected
{
    private const string Check = "attach-role-and-group-policy-unknown-aws-managed-arn-rejected";

    private const string AbsentName = "Sim2realNoSuchManagedPolicy";
    private const string RealName = "AWSLambdaBasicExecutionRole";

    /// <summary>
    /// AttachRolePolicy and AttachGroupPolicy refuse an aws-namespace ARN naming no policy, and a real
    /// policy's ARN under the wrong path, with NoSuchEntity, attaching nothing; the same policy under its
    /// own /service-role/ path in the caller's partition then attaches to both.
    /// </summary>
    [Test]
    [DisplayName("iam.attach-role-and-group-policy-unknown-aws-managed-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-mpol-bad-");
        var group = FidelityContext.UniqueName("sim2real-behav-mpol-bad-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group });
        ctx.OnCleanup(Teardown(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group }), "NoSuchEntity"));

        var partition = roleArn.Split(":").ToList()[1];
        var absent = $"arn:{partition}:iam::aws:policy/{AbsentName}";
        var wrongPath = $"arn:{partition}:iam::aws:policy/{RealName}";
        var real = $"arn:{partition}:iam::aws:policy/service-role/{RealName}";

        foreach (var arn in new[] { absent, wrongPath })
        {
            var expected = ("NoSuchEntity", $"Policy {arn} does not exist or is not attachable.");
            var got = await Error(() => iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = role, PolicyArn = arn }));
            Ensure(got == expected, $"AttachRolePolicy({Py.Repr(arn)}): expected {Py.Repr(expected)}, got {Py.Repr(got)}");
            got = await Error(() => iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = group, PolicyArn = arn }));
            Ensure(got == expected, $"AttachGroupPolicy({Py.Repr(arn)}): expected {Py.Repr(expected)}, got {Py.Repr(got)}");
        }

        Ensure((await RoleAttached(iam, role)).SetEquals([]), "a refused AttachRolePolicy left an attachment");
        Ensure((await GroupAttached(iam, group)).SetEquals([]), "a refused AttachGroupPolicy left an attachment");

        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = role, PolicyArn = real });
        ctx.OnCleanup(Teardown(() => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = real }), "NoSuchEntity"));
        await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = group, PolicyArn = real });
        ctx.OnCleanup(Teardown(
            () => iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = group, PolicyArn = real }),
            "NoSuchEntity"));
        Ensure((await RoleAttached(iam, role)).SetEquals([real]), $"role {Py.Repr(role)} after attaching {Py.Repr(real)}");
        Ensure((await GroupAttached(iam, group)).SetEquals([real]), $"group {Py.Repr(group)} after attaching {Py.Repr(real)}");
    }

    /// <summary>
    /// (code, message) of the refused call; an unexpected success is a failure.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded with {Py.Repr(result)}");

    private static async Task<HashSet<string>> RoleAttached(AmazonIdentityManagementServiceClient iam, string role)
    {
        var found = new HashSet<string>();
        await foreach (var page in iam.Paginators.ListAttachedRolePolicies(new ListAttachedRolePoliciesRequest { RoleName = role }).Responses)
        {
            foreach (var p in (page.AttachedPolicies ?? []))
            {
                found.Add(p.PolicyArn);
            }
        }

        return found;
    }

    private static async Task<HashSet<string>> GroupAttached(AmazonIdentityManagementServiceClient iam, string group)
    {
        var found = new HashSet<string>();
        await foreach (var page in iam.Paginators.ListAttachedGroupPolicies(new ListAttachedGroupPoliciesRequest { GroupName = group }).Responses)
        {
            foreach (var p in (page.AttachedPolicies ?? []))
            {
                found.Add(p.PolicyArn);
            }
        }

        return found;
    }
}
