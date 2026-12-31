// Translated from behavioral/iam/check_asgssh_role_in_instance_profile_delete_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.asgssh-role-in-instance-profile-delete-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AsgsshRoleInInstanceProfileDeleteRejected
{
    private const string InProfile = "Cannot delete entity, must remove roles from instance profile first.";
    private const string PolicyAttached = "Cannot delete entity, must detach all policies first.";

    private static readonly JsonNode? Ec2Trust = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    };

    private const string SsmCore = "arn:aws:iam::aws:policy/AmazonSSMManagedInstanceCore";

    /// <summary>
    /// An instance profile and an attached managed policy block DeleteRole independently: clearing only one
    /// still leaves the other's DeleteConflict standing, and only clearing both lets the identical delete
    /// through.
    /// </summary>
    [Test]
    [DisplayName("iam.asgssh-role-in-instance-profile-delete-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = await Role(ctx, iam);
        var profile = await Profile(ctx, iam, role);
        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = role, PolicyArn = SsmCore });
        ctx.OnCleanup(() => Teardown(() => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = SsmCore })));

        var (code, message) = await Error(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        Ensure(
            (code, message) == ("DeleteConflict", InProfile),
            $"role in a profile and carrying an attached policy: expected ('DeleteConflict', {Py.Repr(InProfile)}), got {Py.Repr((code, message))}");
        var held = ((await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile })).InstanceProfile.Roles ?? []).Select(r => r.RoleName).ToList();
        Ensure(held.SequenceEqual([role]), $"the refusal must leave the role in the profile; got {Py.Repr(held)}");

        // Clear only the profile membership: the attached policy is now the sole dependency.
        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = profile, RoleName = role });
        (code, message) = await Error(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        Ensure(
            (code, message) == ("DeleteConflict", PolicyAttached),
            $"profile cleared but the policy is still attached: expected ('DeleteConflict', {Py.Repr(PolicyAttached)}), got {Py.Repr((code, message))}");
        var attached = ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToHashSet();
        Ensure(attached.Contains(SsmCore), $"the refusal must leave the policy attached; got {Py.Repr(attached)}");

        // Clear the remaining dependency: the identical delete now goes through.
        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = SsmCore });
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role });
        (code, message) = await Error(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = role }));
        Ensure(
            (code, message) == ("NoSuchEntity", $"The role with name {role} cannot be found."),
            $"after both repairs {role} should be gone; get_role gave {Py.Repr((code, message))}");
    }

    /// <summary>
    /// (code, message) of a call real AWS refuses; an unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call succeeded: {Py.Repr(result)}");

    /// <summary>
    /// Run undo() for on_cleanup; only the resource's own not-found codes mean it is gone.
    /// </summary>
    private static async Task Teardown(Func<Task> undo, params string[] notFound)
    {
        try
        {
            await undo();
        }
        catch (AmazonServiceException exc)
        {
            if (!((string[])[.. notFound, "NoSuchEntity"]).Contains(exc.ErrorCode))
            {
                throw;
            }
        }
    }

    /// <summary>
    /// An EC2-assumable role, deleted at cleanup.
    /// </summary>
    private static async Task<string> Role(FidelityContext ctx, AmazonIdentityManagementServiceClient iam)
    {
        var name = FidelityContext.UniqueName("sim2real-asgssh-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(Ec2Trust),
            Tags = [new Tag { Key = "sim2real", Value = "asgssh" }],
        });
        ctx.OnCleanup(() => Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name })));
        return name;
    }

    /// <summary>
    /// An instance profile holding `role`; both are removed at cleanup.
    /// </summary>
    private static async Task<string> Profile(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string role)
    {
        var name = FidelityContext.UniqueName("sim2real-asgssh-profile-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest
        {
            InstanceProfileName = name,
            Tags = [new Tag { Key = "sim2real", Value = "asgssh" }],
        });
        ctx.OnCleanup(() => Teardown(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = name })));
        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = name, RoleName = role });
        ctx.OnCleanup(() => Teardown(() => iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
        {
            InstanceProfileName = name,
            RoleName = role,
        })));
        return name;
    }
}
