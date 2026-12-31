// Translated from behavioral/iam/check_remove_role_from_instance_profile.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.remove-role-from-instance-profile</summary>
[Category("AwsEvaluationSuite")]
public sealed class RemoveRoleFromInstanceProfile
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

    private const string Check = "remove-role-from-instance-profile";

    /// <summary>
    /// RemoveRoleFromInstanceProfile -&gt; GetInstanceProfile shows empty roles; repeating the removal on
    /// the now-detached role raises NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.remove-role-from-instance-profile")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var iam = ctx.Iam;
        var role = FidelityContext.UniqueName("sim2real-behav-role-");
        await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = MinimalTrustPolicy,
            Path = "/",
            Tags = [new Tag { Key = "sim2real:check", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        var profile = FidelityContext.UniqueName("sim2real-behav-ip-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest
        {
            InstanceProfileName = profile,
            Path = "/",
            Tags = [new Tag { Key = "sim2real:check", Value = Check }],
        });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profile }));
        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profile, RoleName = role });
        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = profile, RoleName = role });
        var resp = await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile });
        var roles = (resp.InstanceProfile.Roles ?? []);
        Ensure(Py.Equal(roles, Array.Empty<object>()), $"expected no roles on {profile} after remove, got {Py.Repr(roles)}");

        var succeeded1 = false;
        try
        {
            await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest { InstanceProfileName = profile, RoleName = role });
            succeeded1 = true;
        }
        catch (AmazonServiceException err)
        {
            var code = err.ErrorCode;
            Ensure(code == "NoSuchEntity", $"expected NoSuchEntity on repeat remove, got {code}");
            var message = err.Message;
            var expected = $"Role {role} in Instance Profile {profile} cannot be found.";
            Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        }

        if (succeeded1)
        {
            throw Fail("repeat RemoveRoleFromInstanceProfile on a detached role unexpectedly succeeded");
        }

        var stillEmpty = ((await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profile })).InstanceProfile.Roles ?? []);
        Ensure(Py.Equal(stillEmpty, Array.Empty<object>()), $"expected no roles on {profile} after failed repeat remove, got {Py.Repr(stillEmpty)}");
    }
}
