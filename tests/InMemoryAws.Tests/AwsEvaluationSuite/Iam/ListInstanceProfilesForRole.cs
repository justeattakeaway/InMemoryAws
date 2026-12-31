// Translated from behavioral/iam/check_list_instance_profiles_for_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.list-instance-profiles-for-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListInstanceProfilesForRole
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

    /// <summary>
    /// ListInstanceProfilesForRole returns exactly the profiles that contain the role, and drops one once
    /// removed.
    /// </summary>
    [Test]
    [DisplayName("iam.list-instance-profiles-for-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));

        var member = FidelityContext.UniqueName("sim2real-behav-ip-member-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = member, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = member }));

        var unrelated = FidelityContext.UniqueName("sim2real-behav-ip-unrelated-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = unrelated, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = unrelated }));

        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = member, RoleName = role });

        var resp = await iam.ListInstanceProfilesForRoleAsync(new ListInstanceProfilesForRoleRequest { RoleName = role });
        var ipNames = (resp.InstanceProfiles ?? []).Select(ip => ip.InstanceProfileName).ToList();
        Ensure(ipNames.Contains(member), $"expected {member} in ListInstanceProfilesForRole, got {Py.Repr(ipNames)}");
        Ensure(
            !ipNames.Contains(unrelated),
            $"unrelated profile {unrelated} (role never attached) leaked into ListInstanceProfilesForRole: {Py.Repr(ipNames)}");

        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = member, RoleName = role });
        var respAfter = await iam.ListInstanceProfilesForRoleAsync(new ListInstanceProfilesForRoleRequest { RoleName = role });
        var ipNamesAfter = (respAfter.InstanceProfiles ?? []).Select(ip => ip.InstanceProfileName).ToList();
        Ensure(
            !ipNamesAfter.Contains(member),
            $"{member} still in ListInstanceProfilesForRole after RemoveRoleFromInstanceProfile: {Py.Repr(ipNamesAfter)}");
    }
}
