// Translated from behavioral/iam/check_reject_delete_role_still_in_instance_profile.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.reject-delete-role-still-in-instance-profile</summary>
[Category("AwsEvaluationSuite")]
public sealed class RejectDeleteRoleStillInInstanceProfile
{
    // A minimal, syntactically valid trust policy for a role whose trust
    // relationship semantics this check does not care about.
    private static readonly string DefaultTrustPolicy = Dumps(new JsonObject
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
    /// A role that is still a member of an instance profile cannot be deleted; the role must be removed
    /// from the profile first.
    /// </summary>
    [Test]
    [DisplayName("iam.reject-delete-role-still-in-instance-profile")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var roleName = FidelityContext.UniqueName("sim2real-behav-iam-ip-role-");
        var profileName = FidelityContext.UniqueName("sim2real-behav-iam-ip-profile-");

        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = DefaultTrustPolicy });
        ctx.OnCleanup(() => DeleteRoleDetachingProfiles(iam, roleName));
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = profileName });
        ctx.OnCleanup(() => DeleteInstanceProfile(iam, profileName));
        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = profileName, RoleName = roleName });

        var (code, message) = await ErrorCode(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));
        Ensure(code == "DeleteConflict", $"expected DeleteConflict for role still in an instance profile, got {code}");
        var expected = "Cannot delete entity, must remove roles from instance profile first.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // The role must still exist and still be attached to the profile.
        Ensure(
            (await iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })).Role.RoleName == roleName,
            "iam.get_role(RoleName=role_name)['Role']['RoleName'] == role_name");
        var got = (await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName })).InstanceProfile;
        Ensure(
            ((got.Roles ?? []).Select(r => r.RoleName).ToList()).SequenceEqual([roleName]),
            "[r['RoleName'] for r in got['Roles']] == [role_name]");

        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            RoleName = roleName,
        });
        await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName });
        await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });

        // The identical calls that were refused above must now succeed: prove it with an
        // independent read rather than trusting the delete calls not to have raised.
        var (codeProfileGone, messageProfileGone) = await ErrorCode(() => iam.GetInstanceProfileAsync(new GetInstanceProfileRequest
        {
            InstanceProfileName = profileName,
        }));
        Ensure(
            codeProfileGone == "NoSuchEntity",
            $"instance profile should be gone once its role was removed and it was deleted, got {codeProfileGone}");
        expected = $"Instance Profile {profileName} cannot be found.";
        Ensure(messageProfileGone == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(messageProfileGone)}");
        var (codeRoleGone, messageRoleGone) = await ErrorCode(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName }));
        Ensure(codeRoleGone == "NoSuchEntity", $"role should be gone once removed from the instance profile and deleted, got {codeRoleGone}");
        expected = $"The role with name {roleName} cannot be found.";
        Ensure(messageRoleGone == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(messageRoleGone)}");
    }

    /// <summary>
    /// Call fn(); return its botocore (error code, error message). An unexpected SUCCESS raises, because
    /// accepting a call real AWS refuses (or still finding a resource that was just deleted) is the
    /// strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> ErrorCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// An instance profile must be emptied of roles before it can be deleted.
    /// </summary>
    private static async Task DeleteInstanceProfile(AmazonIdentityManagementServiceClient iam, string profileName)
    {
        InstanceProfile profile = default!;
        try
        {
            profile = (await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName })).InstanceProfile;
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode == "NoSuchEntity")
            {
                return;
            }

            throw;
        }

        foreach (var role in (profile.Roles ?? []))
        {
            try
            {
                await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
                {
                    InstanceProfileName = profileName,
                    RoleName = role.RoleName,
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

        try
        {
            await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// DeleteRole is exactly what this check proves is refused while the role is still in an instance
    /// profile, so teardown must detach first.
    /// </summary>
    private static async Task DeleteRoleDetachingProfiles(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            foreach (var profile in ((await iam.ListInstanceProfilesForRoleAsync(new ListInstanceProfilesForRoleRequest { RoleName = roleName })).InstanceProfiles ?? []))
            {
                try
                {
                    await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
                    {
                        InstanceProfileName = profile.InstanceProfileName,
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
        }
        catch (AmazonServiceException err)
        {
            if (err.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }

        try
        {
            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }
}
