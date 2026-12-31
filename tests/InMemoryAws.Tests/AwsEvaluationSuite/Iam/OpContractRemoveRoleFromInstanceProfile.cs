// Translated from behavioral/iam/check_op_contract_remove_role_from_instance_profile.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-remove-role-from-instance-profile</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractRemoveRoleFromInstanceProfile
{
    /// <summary>
    /// RemoveRoleFromInstanceProfile detaches the role so GetInstanceProfile.Roles becomes empty; calling
    /// it again for a role no longer attached raises NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-remove-role-from-instance-profile")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-");
        var profileName = FidelityContext.UniqueName("sim2real-behav-profile-");
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = [new Tag { Key = "sim2real", Value = "op-contract-remove-role-from-instance-profile" }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            Tags = [new Tag { Key = "sim2real", Value = "op-contract-remove-role-from-instance-profile" }],
        });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName }));
        await WaitRoleVisible(ctx, roleName);

        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profileName, RoleName = roleName });
        var attached = await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName });
        var attachedRoles = (attached.InstanceProfile.Roles ?? []).Select(r => r.RoleName).ToList();
        Ensure(attachedRoles.SequenceEqual([roleName]), $"expected [{roleName}], got {Py.Repr(attachedRoles)}");

        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            RoleName = roleName,
        });
        var detached = await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName });
        var detachedRoles = (detached.InstanceProfile.Roles ?? []);
        Ensure(Py.Equal(detachedRoles, Array.Empty<object>()), $"expected no roles after detach, got {Py.Repr(detachedRoles)}");

        // error boundary: role is no longer attached to this profile
        var (code, message) = await Error(() => iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            RoleName = roleName,
        }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity, got {code}");
        var expected = $"Role {roleName} in Instance Profile {profileName} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        // confirm profile state is unaffected by the failed retry
        var stillEmpty = await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName });
        Ensure(
            Py.Equal((stillEmpty.InstanceProfile.Roles ?? []), Array.Empty<object>()),
            $"expected no roles after rejected retry, got {Py.Repr((stillEmpty.InstanceProfile.Roles ?? []))}");

        // the identifier remains usable: re-attaching after the rejected retry succeeds
        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profileName, RoleName = roleName });
        var reattached = await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName });
        var reattachedRoles = (reattached.InstanceProfile.Roles ?? []).Select(r => r.RoleName).ToList();
        Ensure(reattachedRoles.SequenceEqual([roleName]), $"expected [{roleName}] after reattach, got {Py.Repr(reattachedRoles)}");

        // restore the detached state: both DeleteRole and DeleteInstanceProfile refuse while a role
        // is still attached, and cleanup deletes both independently
        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            RoleName = roleName,
        });
        var final = await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName });
        Ensure(
            Py.Equal((final.InstanceProfile.Roles ?? []), Array.Empty<object>()),
            $"expected no roles before teardown, got {Py.Repr((final.InstanceProfile.Roles ?? []))}");
    }

    /// <summary>
    /// Call fn(); return its error (Code, Message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected this call to be rejected, but it SUCCEEDED and returned {Py.Repr(result)}");

    private static async Task WaitRoleVisible(FidelityContext ctx, string roleName, double timeoutS = 15.0, double intervalS = 1.0)
    {
        var iam = ctx.Iam;
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName });
                return;
            }
            catch (Exception)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"role {roleName} never became visible");
    }
}
