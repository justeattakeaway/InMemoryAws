// Translated from behavioral/iam/check_role_in_two_instance_profiles_delete_rejected_until_removed_from_both.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.role-in-two-instance-profiles-delete-rejected-until-removed-from-both</summary>
[Category("AwsEvaluationSuite")]
public sealed class RoleInTwoInstanceProfilesDeleteRejectedUntilRemovedFromBoth
{
    private const string Check = "role-in-two-instance-profiles-delete-rejected-until-removed-from-both";

    private const string InProfile = "Cannot delete entity, must remove roles from instance profile first.";

    /// <summary>
    /// A role may sit in several instance profiles, and DeleteRole stays refused with DeleteConflict until
    /// it is removed from every one of them; removing it from one profile is not enough.
    /// </summary>
    [Test]
    [DisplayName("iam.role-in-two-instance-profiles-delete-rejected-until-removed-from-both")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = await Role(ctx, iam);
        var first = await Profile(ctx, iam);
        var second = await Profile(ctx, iam);
        await Add(ctx, iam, first, role);
        await Add(ctx, iam, second, role);

        var heldBy = (((await iam.ListInstanceProfilesForRoleAsync(new ListInstanceProfilesForRoleRequest { RoleName = role })).InstanceProfiles ?? []).Select(p => p.InstanceProfileName)).Order(StringComparer.Ordinal).ToList();
        Ensure(
            heldBy.SequenceEqual(new[] { first, second }.Order(StringComparer.Ordinal).ToList()),
            $"the role must be in both profiles before the deletes; ListInstanceProfilesForRole gave {heldBy.Count} profile(s): {Py.Repr(heldBy)}");

        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = first, RoleName = role });
        var got = await Error(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        Ensure(
            got == ("DeleteConflict", InProfile),
            $"DeleteRole while the role is still in the second profile: expected ('DeleteConflict', {Py.Repr(InProfile)}), got {Py.Repr(got)}");
        Ensure((await iam.GetRoleAsync(new GetRoleRequest { RoleName = role })).Role.RoleName == role, "the refused delete removed the role");
        var left = ((await iam.ListInstanceProfilesForRoleAsync(new ListInstanceProfilesForRoleRequest { RoleName = role })).InstanceProfiles ?? []).Select(p => p.InstanceProfileName).ToList();
        Ensure(left.SequenceEqual([second]), $"after one removal only the second profile may hold the role; got {Py.Repr(left)}");
        var emptied = ((await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = first })).InstanceProfile.Roles ?? []);
        Ensure(Py.Equal(emptied, Array.Empty<object>()), $"the first profile must be empty after the removal; got {Py.Repr(emptied)}");

        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = second, RoleName = role });
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role });
        got = await Error(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = role }));
        var want = ("NoSuchEntity", $"The role with name {role} cannot be found.");
        Ensure(got == want, $"once out of both profiles the delete must take: expected {Py.Repr(want)}, got {Py.Repr(got)}");
    }

    /// <summary>
    /// (code, message) of a call real AWS refuses; an unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call succeeded: {Py.Repr(result)}");

    /// <summary>
    /// A tagged EC2-trusted role with no policies, deleted at cleanup.
    /// </summary>
    private static async Task<string> Role(FidelityContext ctx, AmazonIdentityManagementServiceClient iam)
    {
        var name = FidelityContext.UniqueName("sim2real-ip2-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }), "NoSuchEntity"));
        return name;
    }

    /// <summary>
    /// A tagged, empty instance profile, deleted at cleanup.
    /// </summary>
    private static async Task<string> Profile(FidelityContext ctx, AmazonIdentityManagementServiceClient iam)
    {
        var name = FidelityContext.UniqueName("sim2real-ip2-prof-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest
        {
            InstanceProfileName = name,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = name }),
            "NoSuchEntity"));
        return name;
    }

    /// <summary>
    /// Put role into profile; cleanup removes it again before either is deleted.
    /// </summary>
    private static async Task Add(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string profile, string role)
    {
        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profile, RoleName = role });
        ctx.OnCleanup(Teardown(
            () => iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = profile, RoleName = role }),
            "NoSuchEntity"));
    }
}
