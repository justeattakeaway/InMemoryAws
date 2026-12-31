// Translated from behavioral/iam/check_list_entities_for_policy_usage_and_entity_filters_isolate_matches.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-entities-for-policy-usage-and-entity-filters-isolate-matches</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListEntitiesForPolicyUsageAndEntityFiltersIsolateMatches
{
    private const string Check = "list-entities-for-policy-usage-and-entity-filters-isolate-matches";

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
    /// ListEntitiesForPolicy's PolicyUsageFilter separates a role that holds the policy as its permissions
    /// boundary from one that holds it as an attached permissions policy, and EntityFilter restricts the
    /// response to one entity type at a time.
    /// </summary>
    [Test]
    [DisplayName("iam.list-entities-for-policy-usage-and-entity-filters-isolate-matches")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var policyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName("sim2real-behav-lefp-pol-"),
            PolicyDocument = PolicyDoc,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }));

        var attachedRole = FidelityContext.UniqueName("sim2real-behav-lefp-attached-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = attachedRole, AssumeRolePolicyDocument = TrustPolicy });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = attachedRole }));
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = attachedRole, PolicyArn = policyArn });
        ctx.OnCleanup(() => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = attachedRole, PolicyArn = policyArn }));

        var boundedRole = FidelityContext.UniqueName("sim2real-behav-lefp-bounded-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = boundedRole,
            AssumeRolePolicyDocument = TrustPolicy,
            PermissionsBoundary = policyArn,
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = boundedRole }));

        var groupName = FidelityContext.UniqueName("sim2real-behav-lefp-group-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = groupName });
        ctx.OnCleanup(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = groupName }));
        await iam.AttachGroupPolicyAsync(new AttachGroupPolicyRequest { GroupName = groupName, PolicyArn = policyArn });
        ctx.OnCleanup(() => iam.DetachGroupPolicyAsync(new DetachGroupPolicyRequest { GroupName = groupName, PolicyArn = policyArn }));

        var asPolicy = await iam.ListEntitiesForPolicyAsync(new ListEntitiesForPolicyRequest
        {
            PolicyArn = policyArn,
            PolicyUsageFilter = "PermissionsPolicy",
        });
        Ensure(
            ((asPolicy.PolicyRoles ?? []).Select(r => r.RoleName).ToHashSet()).SetEquals([attachedRole]),
            $"PolicyUsageFilter=PermissionsPolicy must list only the attached role, got {Py.Repr((asPolicy.PolicyRoles ?? []).Select(r => r.RoleName).ToList())}");
        Ensure(
            ((asPolicy.PolicyGroups ?? []).Select(g => g.GroupName).ToHashSet()).SetEquals([groupName]),
            $"PolicyUsageFilter=PermissionsPolicy must list the attached group, got {Py.Repr((asPolicy.PolicyGroups ?? []).Select(g => g.GroupName).ToList())}");
        Ensure(Py.Equal((asPolicy.PolicyUsers ?? []), Array.Empty<object>()), $"expected no users, got {Py.Repr((asPolicy.PolicyUsers ?? []))}");

        var asBoundary = await iam.ListEntitiesForPolicyAsync(new ListEntitiesForPolicyRequest
        {
            PolicyArn = policyArn,
            PolicyUsageFilter = "PermissionsBoundary",
        });
        Ensure(
            ((asBoundary.PolicyRoles ?? []).Select(r => r.RoleName).ToHashSet()).SetEquals([boundedRole]),
            $"PolicyUsageFilter=PermissionsBoundary must list only the bounded role, got {Py.Repr((asBoundary.PolicyRoles ?? []).Select(r => r.RoleName).ToList())}");
        Ensure(
            Py.Equal((asBoundary.PolicyGroups ?? []), Array.Empty<object>()),
            $"expected no groups as a boundary user, got {Py.Repr((asBoundary.PolicyGroups ?? []))}");
        Ensure(
            Py.Equal((asBoundary.PolicyUsers ?? []), Array.Empty<object>()),
            $"expected no users as a boundary user, got {Py.Repr((asBoundary.PolicyUsers ?? []))}");

        var roleFiltered = await iam.ListEntitiesForPolicyAsync(new ListEntitiesForPolicyRequest { PolicyArn = policyArn, EntityFilter = "Role" });
        Ensure(
            ((roleFiltered.PolicyRoles ?? []).Select(r => r.RoleName).ToHashSet()).SetEquals([attachedRole, boundedRole]),
            $"EntityFilter=Role must list both roles regardless of usage, got {Py.Repr((roleFiltered.PolicyRoles ?? []).Select(r => r.RoleName).ToList())}");
        Ensure(
            Py.Equal((roleFiltered.PolicyGroups ?? []), Array.Empty<object>()),
            $"EntityFilter=Role must exclude groups, got {Py.Repr((roleFiltered.PolicyGroups ?? []))}");
        Ensure(
            Py.Equal((roleFiltered.PolicyUsers ?? []), Array.Empty<object>()),
            $"EntityFilter=Role must exclude users, got {Py.Repr((roleFiltered.PolicyUsers ?? []))}");

        var groupFiltered = await iam.ListEntitiesForPolicyAsync(new ListEntitiesForPolicyRequest { PolicyArn = policyArn, EntityFilter = "Group" });
        Ensure(
            ((groupFiltered.PolicyGroups ?? []).Select(g => g.GroupName).ToHashSet()).SetEquals([groupName]),
            $"EntityFilter=Group must list the attached group, got {Py.Repr((groupFiltered.PolicyGroups ?? []).Select(g => g.GroupName).ToList())}");
        Ensure(
            Py.Equal((groupFiltered.PolicyRoles ?? []), Array.Empty<object>()),
            $"EntityFilter=Group must exclude roles, got {Py.Repr((groupFiltered.PolicyRoles ?? []))}");
        Ensure(
            Py.Equal((groupFiltered.PolicyUsers ?? []), Array.Empty<object>()),
            $"EntityFilter=Group must exclude users, got {Py.Repr((groupFiltered.PolicyUsers ?? []))}");
    }
}
