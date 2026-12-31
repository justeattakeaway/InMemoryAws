// Translated from behavioral/iam/check_delete_instance_profile_with_role.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.delete-instance-profile-with-role</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteInstanceProfileWithRole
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

    private const string ErrDeleteConflict = "DeleteConflict";
    private const string ErrNoSuchEntity = "NoSuchEntity";

    /// <summary>
    /// DeleteInstanceProfile with a role attached fails DeleteConflict and the profile survives; once the
    /// role is removed the same delete succeeds. A role-free control profile deletes cleanly.
    /// </summary>
    [Test]
    [DisplayName("iam.delete-instance-profile-with-role")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var controlProfile = FidelityContext.UniqueName("sim2real-behav-ip-ctrl-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = controlProfile, Path = "/" });
        await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = controlProfile });
        var (controlCode, controlMessage) = await ErrCode(() => iam.GetInstanceProfileAsync(new GetInstanceProfileRequest
        {
            InstanceProfileName = controlProfile,
        }));
        Ensure(controlCode == ErrNoSuchEntity, $"positive control: expected {ErrNoSuchEntity} after a role-free delete, got {Py.Repr(controlCode)}");
        Ensure(
            controlMessage == $"Instance Profile {controlProfile} cannot be found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(controlMessage)}");

        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        var profile = FidelityContext.UniqueName("sim2real-behav-ip-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = profile, Path = "/" });
        ctx.OnCleanup(() => Ignore(
            () => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profile }),
            "NoSuchEntity"));
        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profile, RoleName = role });
        ctx.OnCleanup(() => Ignore(
            () => iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = profile, RoleName = role }),
            "NoSuchEntity"));

        string? message = null;
        string? code = null;
        try
        {
            await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profile });
            code = null;
            message = null;
        }
        catch (AmazonServiceException exc)
        {
            code = exc.ErrorCode;
            message = exc.Message;
        }

        Ensure(code == ErrDeleteConflict, $"Expected {ErrDeleteConflict}, got {Py.Repr(code)}");
        Ensure(
            message == "Cannot delete entity, must remove roles from instance profile first.",
            $"expected the exact DeleteConflict message AWS returns, got {Py.Repr(message)}");

        var survived = await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile });
        Ensure(survived.InstanceProfile.InstanceProfileName == profile, "instance profile should survive a DeleteConflict");

        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = profile, RoleName = role });
        await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profile });

        var (goneCode, goneMessage) = await ErrCode(() => iam.GetInstanceProfileAsync(new GetInstanceProfileRequest
        {
            InstanceProfileName = profile,
        }));
        Ensure(goneCode == ErrNoSuchEntity, $"instance profile should be gone once its role is removed, got {Py.Repr(goneCode)}");
        Ensure(
            goneMessage == $"Instance Profile {profile} cannot be found.",
            $"expected the exact NoSuchEntity message AWS returns, got {Py.Repr(goneMessage)}");
    }

    private static Task<(string Code, string Message)> ErrCode(Func<Task> fn) =>
        IamFidelity.Error(fn, "expected a ClientError, call succeeded");
}
