// Translated from behavioral/iam/check_op_contract_add_role_to_instance_profile.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-add-role-to-instance-profile</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractAddRoleToInstanceProfile
{
    private const string Check = "op-contract-add-role-to-instance-profile";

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

    /// <summary>
    /// An instance profile holds one role: AddRoleToInstanceProfile with a second role fails with
    /// LimitExceeded and its exact message leaving the first, and succeeds once the first is removed.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-add-role-to-instance-profile")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var profileName = FidelityContext.UniqueName("sim2real-ip-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName }));

        var role1 = await CreateRole(ctx, iam);
        var role2 = await CreateRole(ctx, iam);

        // positive control: role1 attaches and is visible on an independent read
        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profileName, RoleName = role1 });
        var role1Attached = new Dictionary<string, bool> { ["value"] = true };

        async Task CleanupRole1()
        {
            if (role1Attached["value"])
            {
                await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
                {
                    InstanceProfileName = profileName,
                    RoleName = role1,
                });
            }
        }

        ctx.OnCleanup(CleanupRole1);

        var profile = await PollUntil(
            async () => (await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName })).InstanceProfile,
            p => (p!.Roles ?? []).Any(r => r.RoleName == role1));
        List<string> roleNames = (profile!.Roles ?? []).Select(r => r.RoleName).ToList();
        Ensure(roleNames.SequenceEqual([role1]), $"expected only {Py.Repr(role1)} attached, got {Py.Repr(roleNames)}");

        // break: the slot is occupied, so the second role must be rejected
        var (code, message) = await Error(() => iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            RoleName = role2,
        }));
        Ensure(code == "LimitExceeded", $"expected LimitExceeded (max 1 role/instance-profile), got {code}");
        var expected = "Cannot exceed quota for InstanceSessionsPerInstanceProfile: 1";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // effect absent: the rejected role never appears, via an independent read
        var rejectedProfile = (await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName })).InstanceProfile;
        var rejectedRoleNames = (rejectedProfile.Roles ?? []).Select(r => r.RoleName).ToList();
        Ensure(
            rejectedRoleNames.SequenceEqual([role1]),
            $"rejected AddRoleToInstanceProfile must not add {Py.Repr(role2)}, got {Py.Repr(rejectedRoleNames)}");

        // restore: free the slot, then the identical call succeeds
        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            RoleName = role1,
        });
        role1Attached["value"] = false;
        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profileName, RoleName = role2 });
        ctx.OnCleanup(() => iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            RoleName = role2,
        }));

        var restoredProfile = await PollUntil(
            async () => (await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName })).InstanceProfile,
            p => (p!.Roles ?? []).Any(r => r.RoleName == role2));
        var restoredRoleNames = (restoredProfile!.Roles ?? []).Select(r => r.RoleName).ToList();
        Ensure(restoredRoleNames.SequenceEqual([role2]), $"freeing the slot must let {Py.Repr(role2)} attach, got {Py.Repr(restoredRoleNames)}");
    }

    private static async Task<string> CreateRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam)
    {
        var name = FidelityContext.UniqueName("sim2real-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = TrustPolicy,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name }));
        return name;
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 15.0, double intervalS = 1.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        T last = default!;

        while (FidelityTime.Monotonic() < deadline)
        {
            last = await probe();

            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"condition not met within {timeoutS}s; last={Py.Str(last)}");
    }

    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
