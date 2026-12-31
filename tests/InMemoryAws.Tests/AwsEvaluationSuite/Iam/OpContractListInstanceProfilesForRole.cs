// Translated from behavioral/iam/check_op_contract_list_instance_profiles_for_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-list-instance-profiles-for-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListInstanceProfilesForRole
{
    /// <summary>
    /// ListInstanceProfilesForRole reflects the role's profile membership; bogus role -&gt;
    /// NoSuchEntityException.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-list-instance-profiles-for-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = TrustDoc() });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var profileName = FidelityContext.UniqueName("sim2real-behav-ip-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = profileName });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName }));

        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profileName, RoleName = roleName });
        ctx.OnCleanup(() => RemoveRoleIfAttached(iam, profileName, roleName));

        var resp = await iam.ListInstanceProfilesForRoleAsync(new ListInstanceProfilesForRoleRequest { RoleName = roleName });
        var names = (resp.InstanceProfiles ?? []).Select(p => p.InstanceProfileName).ToList();
        Ensure(names.Contains(profileName), $"{profileName} missing from ListInstanceProfilesForRole: {Py.Repr(names)}");
        var match = ((resp.InstanceProfiles ?? []).Where(p => p.InstanceProfileName == profileName)).First();
        Ensure((match.Roles ?? [])[0].RoleName == roleName, $"expected {roleName} attached to {profileName}, got {Py.Repr((match.Roles ?? []))}");

        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            RoleName = roleName,
        });
        var respAfter = await iam.ListInstanceProfilesForRoleAsync(new ListInstanceProfilesForRoleRequest { RoleName = roleName });
        var namesAfter = (respAfter.InstanceProfiles ?? []).Select(p => p.InstanceProfileName).ToList();
        Ensure(
            !namesAfter.Contains(profileName),
            $"{profileName} still in ListInstanceProfilesForRole after remove_role_from_instance_profile: {Py.Repr(namesAfter)}");

        var missingRole = FidelityContext.UniqueName("sim2real-nonexistent-");
        var (code, message) = await Error(() => iam.ListInstanceProfilesForRoleAsync(new ListInstanceProfilesForRoleRequest
        {
            RoleName = missingRole,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"The role with name {missingRole} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }

    private static string TrustDoc()
    {
        return Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
    }

    private static async Task RemoveRoleIfAttached(AmazonIdentityManagementServiceClient iam, string profileName, string roleName)
    {
        try
        {
            await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
            {
                InstanceProfileName = profileName,
                RoleName = roleName,
            });
        }
        catch (AmazonServiceException err)
        {
            if (err.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected this call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");
}
