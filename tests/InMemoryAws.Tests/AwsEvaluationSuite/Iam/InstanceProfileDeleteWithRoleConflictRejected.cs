// Translated from behavioral/iam/check_instance_profile_delete_with_role_conflict_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.instance-profile-delete-with-role-conflict-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class InstanceProfileDeleteWithRoleConflictRejected
{
    /// <summary>
    /// DeleteInstanceProfile must be rejected with DeleteConflict while a role is still associated with the
    /// instance profile (state-conflict boundary distinct from the role/group attached-policy conflicts
    /// covered elsewhere).
    /// </summary>
    [Test]
    [DisplayName("iam.instance-profile-delete-with-role-conflict-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var profileName = FidelityContext.UniqueName("sim2real-behav-instprofile-");
        var roleName = FidelityContext.UniqueName("sim2real-behav-instprofilerole-");

        // positive control: DeleteInstanceProfile succeeds on a profile with no role attached,
        // so the DeleteConflict asserted below is specific to the role association, not a sign
        // that deletes are refused outright.
        var controlProfile = FidelityContext.UniqueName("sim2real-behav-instprofilectl-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest
        {
            InstanceProfileName = controlProfile,
            Tags = [new Tag { Key = "sim2real", Value = "behavioral" }],
        });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = controlProfile }),
            "NoSuchEntity"));
        await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = controlProfile });

        var trustPolicy = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
                ["Action"] = "sts:AssumeRole",
            }),
        });
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = trustPolicy,
            Tags = [new Tag { Key = "sim2real", Value = "behavioral" }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            Tags = [new Tag { Key = "sim2real", Value = "behavioral" }],
        });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName }),
            "NoSuchEntity"));

        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profileName, RoleName = roleName });
        ctx.OnCleanup(() => Ignore(
            () => iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
            {
                InstanceProfileName = profileName,
                RoleName = roleName,
            }),
            "NoSuchEntity"));

        var (code, msg) = await Error(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName }));
        Ensure(code == "DeleteConflict", $"expected DeleteConflict, got {Py.Repr(code)}");
        var want = "Cannot delete entity, must remove roles from instance profile first.";
        Ensure(msg == want, $"DeleteConflict message: wanted {Py.Repr(want)}, got {Py.Repr(msg)}");

        // the instance profile must still exist, still holding the role, after the rejected delete
        var got = (await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName })).InstanceProfile;
        Ensure(
            (got.Roles ?? []).Any(r => r.RoleName == roleName),
            $"expected {Py.Repr(roleName)} still attached to {Py.Repr(profileName)} after the rejected delete, got roles {Py.Repr((got.Roles ?? []).Select(r => r.RoleName).ToList())}");

        // once the conflict is resolved, deletion succeeds normally
        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            RoleName = roleName,
        });
        await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName });
        var (codeAfter, msgAfter) = await Error(() => iam.GetInstanceProfileAsync(new GetInstanceProfileRequest
        {
            InstanceProfileName = profileName,
        }));
        Ensure(
            codeAfter == "NoSuchEntity",
            $"expected NoSuchEntity reading {Py.Repr(profileName)} after the resolved delete, got {Py.Repr(codeAfter)}");
        want = $"Instance Profile {profileName} cannot be found.";
        Ensure(msgAfter == want, $"NoSuchEntity message: wanted {Py.Repr(want)}, got {Py.Repr(msgAfter)}");
    }

    /// <summary>
    /// (code, message) of the refused call; an unexpected success is a failure.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded with {Py.Repr(result)}");
}
