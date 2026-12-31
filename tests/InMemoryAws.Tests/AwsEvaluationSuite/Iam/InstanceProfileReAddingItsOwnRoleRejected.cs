// Translated from behavioral/iam/check_instance_profile_re_adding_its_own_role_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.instance-profile-re-adding-its-own-role-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class InstanceProfileReAddingItsOwnRoleRejected
{
    private const string Check = "instance-profile-re-adding-its-own-role-rejected";

    private const string OneRole = "Cannot exceed quota for InstanceSessionsPerInstanceProfile: 1";

    /// <summary>
    /// AddRoleToInstanceProfile is not idempotent: re-adding the role the profile already holds is refused
    /// LimitExceeded and lists the role once, so a retrying provisioner must read before it adds.
    /// </summary>
    [Test]
    [DisplayName("iam.instance-profile-re-adding-its-own-role-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var role = await Role(ctx, iam);
        var profile = await Profile(ctx, iam);

        async Task<List<string>> Roles()
        {
            return ((await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile })).InstanceProfile.Roles ?? []).Select(r => r.RoleName).ToList();
        }

        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profile, RoleName = role });
        ctx.OnCleanup(Teardown(
            () => iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = profile, RoleName = role }),
            "NoSuchEntity"));
        Ensure((await Roles()).SequenceEqual([role]), $"positive control: the first add must land; Roles is {Py.Repr(await Roles())}");

        var got = await Error(() => iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest
        {
            InstanceProfileName = profile,
            RoleName = role,
        }));
        Ensure(
            got == ("LimitExceeded", OneRole),
            $"re-adding the role the profile already holds: expected ('LimitExceeded', {Py.Repr(OneRole)}), got {Py.Repr(got)}");
        Ensure((await Roles()).SequenceEqual([role]), $"the refused re-add must leave the role listed exactly once; got {Py.Repr(await Roles())}");
        var holders = ((await iam.ListInstanceProfilesForRoleAsync(new ListInstanceProfilesForRoleRequest { RoleName = role })).InstanceProfiles ?? []).Select(p => p.InstanceProfileName).ToList();
        Ensure(holders.SequenceEqual([profile]), $"the role must be in exactly this one profile; got {Py.Repr(holders)}");

        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = profile, RoleName = role });
        Ensure((await Roles()).Count == 0, $"removing the role must empty the profile; Roles is {Py.Repr(await Roles())}");
        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profile, RoleName = role });
        Ensure((await Roles()).SequenceEqual([role]), $"with the slot free the identical add must land; Roles is {Py.Repr(await Roles())}");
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
        var name = FidelityContext.UniqueName("sim2real-ipreadd-role-");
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
        var name = FidelityContext.UniqueName("sim2real-ipreadd-prof-");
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
}
