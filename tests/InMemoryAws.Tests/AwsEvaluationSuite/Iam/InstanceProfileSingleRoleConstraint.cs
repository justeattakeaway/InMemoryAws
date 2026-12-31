// Translated from behavioral/iam/check_instance_profile_single_role_constraint.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.instance-profile-single-role-constraint</summary>
[Category("AwsEvaluationSuite")]
public sealed class InstanceProfileSingleRoleConstraint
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

    private const string ErrLimitExceeded = "LimitExceeded";

    /// <summary>
    /// Adding a second role to an instance profile raises LimitExceeded, the rejected role never lands, and
    /// freeing the one slot lets a different role take it. AWS enforces a limit of exactly one role per
    /// instance profile.
    /// </summary>
    [Test]
    [DisplayName("iam.instance-profile-single-role-constraint")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role1 = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role1, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role1 }));
        var role2 = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = role2, AssumeRolePolicyDocument = MinimalTrustPolicy, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role2 }));
        var profile = FidelityContext.UniqueName("sim2real-behav-ip-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = profile, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profile }));

        // Positive control: the profile accepts its first role.
        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profile, RoleName = role1 });

        // Break: a second role is rejected with the specific quota error.
        string? message = null;
        string? code = null;
        try
        {
            await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profile, RoleName = role2 });
            code = null;
            message = null;
        }
        catch (AmazonServiceException exc)
        {
            code = exc.ErrorCode;
            message = exc.Message;
        }

        Ensure(code == ErrLimitExceeded, $"Expected {ErrLimitExceeded}, got {Py.Repr(code)}");
        Ensure(
            message == "Cannot exceed quota for InstanceSessionsPerInstanceProfile: 1",
            $"expected the exact LimitExceeded message AWS returns, got {Py.Repr(message)}");

        // Effect-absent: an independent read shows the rejected role never landed.
        var rolesAfterReject = ((await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile })).InstanceProfile.Roles ?? []);
        Ensure(
            (rolesAfterReject.Select(r => r.RoleName).ToList()).SequenceEqual([role1]),
            $"rejected AddRoleToInstanceProfile must not have added {Py.Repr(role2)}: {Py.Repr(rolesAfterReject)}");

        // Restore: free the one slot.
        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = profile, RoleName = role1 });

        // Identical call now succeeds, and an independent read confirms it.
        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profile, RoleName = role2 });
        ctx.OnCleanup(() => iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
        {
            InstanceProfileName = profile,
            RoleName = role2,
        }));
        var rolesAfterRestore = ((await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile })).InstanceProfile.Roles ?? []);
        Ensure(
            (rolesAfterRestore.Select(r => r.RoleName).ToList()).SequenceEqual([role2]),
            $"freeing the slot must let a different role be added, got {Py.Repr(rolesAfterRestore)}");
    }
}
