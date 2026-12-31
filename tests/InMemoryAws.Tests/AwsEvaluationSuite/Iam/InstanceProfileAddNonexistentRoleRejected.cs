// Translated from behavioral/iam/check_instance_profile_add_nonexistent_role_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.instance-profile-add-nonexistent-role-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class InstanceProfileAddNonexistentRoleRejected
{
    private const string Check = "instance-profile-add-nonexistent-role-rejected";

    /// <summary>
    /// AddRoleToInstanceProfile naming a role that does not exist is refused NoSuchEntity and leaves the
    /// profile empty; once the role is created the identical call attaches it.
    /// </summary>
    [Test]
    [DisplayName("iam.instance-profile-add-nonexistent-role-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var profile = await Profile(ctx, iam);
        var role = FidelityContext.UniqueName("sim2real-ipnorole-role-");

        async Task<List<string>> Roles()
        {
            return ((await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile })).InstanceProfile.Roles ?? []).Select(r => r.RoleName).ToList();
        }

        async Task Add()
        {
            await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profile, RoleName = role });
        }

        var got = await Error(Add);
        var want = ("NoSuchEntity", $"The role with name {role} cannot be found.");
        Ensure(got == want, $"adding a role that does not exist: expected {Py.Repr(want)}, got {Py.Repr(got)}");
        Ensure((await Roles()).Count == 0, $"the refused add must leave the profile empty; Roles is {Py.Repr(await Roles())}");

        await CreateRole(ctx, iam, role);
        ctx.OnCleanup(Teardown(
            () => iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = profile, RoleName = role }),
            "NoSuchEntity"));
        await RetryUntilRoleVisible(Add);
        Ensure((await Roles()).SequenceEqual([role]), $"once the role exists the identical add must attach it; Roles is {Py.Repr(await Roles())}");
        var holders = ((await iam.ListInstanceProfilesForRoleAsync(new ListInstanceProfilesForRoleRequest { RoleName = role })).InstanceProfiles ?? []).Select(p => p.InstanceProfileName).ToList();
        Ensure(holders.SequenceEqual([profile]), $"the new role must be held by exactly this profile; got {Py.Repr(holders)}");
    }

    /// <summary>
    /// (code, message) of a call real AWS refuses; an unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error(Func<Task> fn) =>
        IamFidelity.Error(fn, "expected a refusal, but the call succeeded");

    /// <summary>
    /// Run fn(), retrying only NoSuchEntity while a just-created role propagates; raises on deadline.
    /// </summary>
    private static async Task RetryUntilRoleVisible(Func<Task> fn, double timeoutS = 60.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;

        while (true)
        {
            try
            {
                await fn();
                return;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity" || FidelityTime.Monotonic() > deadline)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// A tagged EC2-trusted role with no policies under name, deleted at cleanup.
    /// </summary>
    private static async Task CreateRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string name)
    {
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
    }

    /// <summary>
    /// A tagged, empty instance profile, deleted at cleanup.
    /// </summary>
    private static async Task<string> Profile(FidelityContext ctx, AmazonIdentityManagementServiceClient iam)
    {
        var name = FidelityContext.UniqueName("sim2real-ipnorole-prof-");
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
