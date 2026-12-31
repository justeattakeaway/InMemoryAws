// Translated from behavioral/iam/check_op_contract_delete_instance_profile.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-deleteInstanceProfile</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractDeleteInstanceProfile
{
    private static readonly JsonNode? TrustPolicy = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "ec2.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    };

    /// <summary>
    /// DeleteInstanceProfile removes an empty profile; DeleteConflict while a role is attached.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-deleteInstanceProfile")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var iam = ctx.Iam;

        // success path
        var profileName = FidelityContext.UniqueName("sim2real-behav-ip-");
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = profileName });
        Ensure(
            ((await Listed(iam)).Select(p => p.InstanceProfileName).ToList()).Contains(profileName),
            "created instance profile not found in ListInstanceProfiles");
        var resp = await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName });
        Ensure((int)resp.HttpStatusCode == 200, $"expected 200 from DeleteInstanceProfile, got {(int)resp.HttpStatusCode}");
        // substantive state check: the profile is actually gone from the account's profile list,
        // not merely that the call returned 200
        List<string> remainingNames = (await Listed(iam)).Select(p => p.InstanceProfileName).ToList();
        Ensure(!remainingNames.Contains(profileName), "deleted instance profile still present in ListInstanceProfiles");
        var (code, message) = await Error(() => iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName }));
        Ensure(code == "NoSuchEntity", $"expected profile gone, got {code}");
        var expected = $"Instance Profile {profileName} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // error boundary: profile with a role attached cannot be deleted
        var conflictProfile = FidelityContext.UniqueName("sim2real-behav-ip-conflict-");
        var roleName = FidelityContext.UniqueName("sim2real-behav-role-for-ip-");
        await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = Dumps(TrustPolicy) });
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = conflictProfile });
        await iam.AddRoleToInstanceProfileAsync(new AddRoleToInstanceProfileRequest { InstanceProfileName = conflictProfile, RoleName = roleName });

        async Task Cleanup()
        {
            try
            {
                await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
                {
                    InstanceProfileName = conflictProfile,
                    RoleName = roleName,
                });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
                {
                    throw;
                }
            }

            try
            {
                await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = conflictProfile });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity")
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

        ctx.OnCleanup(Cleanup);

        var (conflictCode, conflictMessage) = await Error(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest
        {
            InstanceProfileName = conflictProfile,
        }));
        Ensure(conflictCode == "DeleteConflict", $"expected DeleteConflict, got {conflictCode}");
        var expectedConflict = "Cannot delete entity, must remove roles from instance profile first.";
        Ensure(conflictMessage == expectedConflict, $"expected message {Py.Repr(expectedConflict)}, got {Py.Repr(conflictMessage)}");

        // effect absent: the rejected delete must not have removed the profile
        var stillPresent = (await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = conflictProfile })).InstanceProfile;
        Ensure(stillPresent.InstanceProfileName == conflictProfile, "instance profile must survive a DeleteConflict-rejected delete");

        // restore: detach the role, then the identical delete call must succeed
        await iam.RemoveRoleFromInstanceProfileAsync(new RemoveRoleFromInstanceProfileRequest
        {
            InstanceProfileName = conflictProfile,
            RoleName = roleName,
        });
        await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = conflictProfile });
        var (postDeleteCode, postDeleteMessage) = await Error(() => iam.GetInstanceProfileAsync(new GetInstanceProfileRequest
        {
            InstanceProfileName = conflictProfile,
        }));
        Ensure(postDeleteCode == "NoSuchEntity", $"expected profile gone after role detached and delete retried, got {postDeleteCode}");
        var expectedGone = $"Instance Profile {conflictProfile} cannot be found.";
        Ensure(postDeleteMessage == expectedGone, $"expected message {Py.Repr(expectedGone)}, got {Py.Repr(postDeleteMessage)}");
    }

    /// <summary>
    /// Call fn(); return its (code, message). An unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded and returned {Py.Repr(result)}");

    /// <summary>
    /// Every item an IAM listing returns, across all pages.
    /// </summary>
    private static async Task<List<InstanceProfile>> Listed(AmazonIdentityManagementServiceClient iam)
    {
        var found = new List<InstanceProfile>();
        await foreach (var page in iam.Paginators.ListInstanceProfiles(new ListInstanceProfilesRequest()).Responses)
        {
            foreach (var item in (page.InstanceProfiles ?? []))
            {
                found.Add(item);
            }
        }

        return found;
    }
}
