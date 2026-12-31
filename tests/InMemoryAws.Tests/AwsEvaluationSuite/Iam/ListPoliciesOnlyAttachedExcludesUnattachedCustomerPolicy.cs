// Translated from behavioral/iam/check_list_policies_only_attached_excludes_unattached_customer_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-policies-only-attached-excludes-unattached-customer-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListPoliciesOnlyAttachedExcludesUnattachedCustomerPolicy
{
    private const string Check = "list-policies-only-attached-excludes-unattached-customer-policy";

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
    /// ListPolicies(OnlyAttached=True) excludes a customer managed policy with no attachment and includes
    /// one attached to a role, both scoped by a shared PathPrefix.
    /// </summary>
    [Test]
    [DisplayName("iam.list-policies-only-attached-excludes-unattached-customer-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var path = $"/{FidelityContext.UniqueName("sim2real-behav-loa")}/";

        var unattachedName = FidelityContext.UniqueName("sim2real-behav-loa-unattached-");
        var unattachedArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = unattachedName,
            PolicyDocument = PolicyDoc,
            Path = path,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = unattachedArn }));

        var attachedName = FidelityContext.UniqueName("sim2real-behav-loa-attached-");
        var attachedArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = attachedName,
            PolicyDocument = PolicyDoc,
            Path = path,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = attachedArn }));

        var roleName = FidelityContext.UniqueName("sim2real-behav-loa-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = TrustPolicy });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = attachedArn });
        ctx.OnCleanup(() => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = attachedArn }));

        var unfiltered = ((await iam.ListPoliciesAsync(new ListPoliciesRequest { Scope = "Local", PathPrefix = path })).Policies ?? []);
        var unfilteredNames = unfiltered.Select(p => p.PolicyName).ToHashSet();
        Ensure(
            unfilteredNames.SetEquals([unattachedName, attachedName]),
            $"expected both policies without OnlyAttached, got {Py.Repr(unfilteredNames)}");

        var onlyAttached = ((await iam.ListPoliciesAsync(new ListPoliciesRequest { Scope = "Local", PathPrefix = path, OnlyAttached = true })).Policies ?? []);
        var onlyAttachedNames = onlyAttached.Select(p => p.PolicyName).ToHashSet();
        Ensure(
            onlyAttachedNames.SetEquals([attachedName]),
            $"OnlyAttached=True must exclude the unattached policy, got {Py.Repr(onlyAttachedNames)}");

        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = attachedArn });
        var afterDetach = ((await iam.ListPoliciesAsync(new ListPoliciesRequest { Scope = "Local", PathPrefix = path, OnlyAttached = true })).Policies ?? []);
        Ensure(
            Py.Equal(afterDetach, Array.Empty<object>()),
            $"OnlyAttached=True must drop a policy the moment its last attachment is removed, got {Py.Repr(afterDetach)}");
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = roleName, PolicyArn = attachedArn });
    }
}
