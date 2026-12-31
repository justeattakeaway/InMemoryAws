// Translated from behavioral/iam/check_get_instance_profile_contract.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.get-instance-profile-contract</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetInstanceProfileContract
{
    private const string Check = "get-instance-profile-contract";

    /// <summary>
    /// GetInstanceProfile: success-path field contract, NoSuchEntity for a name never created, and
    /// NoSuchEntity for a name that existed and was just deleted.
    /// </summary>
    [Test]
    [DisplayName("iam.get-instance-profile-contract")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var profileName = FidelityContext.UniqueName("sim2real-gip-profile-");
        var created = await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });

        async Task Cleanup()
        {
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

        ctx.OnCleanup(Cleanup);

        var resp = await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName });
        var profile = resp.InstanceProfile;
        Ensure(
            profile.InstanceProfileName == profileName,
            $"expected InstanceProfileName {Py.Repr(profileName)}, got {Py.Repr(profile.InstanceProfileName)}");
        Ensure(
            profile.Arn == created.InstanceProfile.Arn,
            $"GetInstanceProfile Arn {Py.Repr(profile.Arn)} != CreateInstanceProfile Arn {Py.Repr(created.InstanceProfile.Arn)}");
        Ensure(
            profile.InstanceProfileId == created.InstanceProfile.InstanceProfileId,
            $"GetInstanceProfile InstanceProfileId {Py.Repr(profile.InstanceProfileId)} != CreateInstanceProfile InstanceProfileId {Py.Repr(created.InstanceProfile.InstanceProfileId)}");
        Ensure(
            Py.Equal((profile.Roles ?? []), Array.Empty<object>()),
            $"expected no roles on a freshly created profile, got {Py.Repr((profile.Roles ?? []))}");

        var never = FidelityContext.UniqueName("sim2real-nope-");
        var (code, message) = await Error(() => iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = never }));
        Ensure(code == "NoSuchEntity", $"expected NoSuchEntity for a name never created, got {code}");
        var expected = $"Instance Profile {never} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        await iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName });
        var (codeAfterDelete, messageAfterDelete) = await Error(() => iam.GetInstanceProfileAsync(new GetInstanceProfileRequest
        {
            InstanceProfileName = profileName,
        }));
        Ensure(codeAfterDelete == "NoSuchEntity", $"expected NoSuchEntity for a just-deleted profile, got {codeAfterDelete}");
        expected = $"Instance Profile {profileName} cannot be found.";
        Ensure(messageAfterDelete == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(messageAfterDelete)}");
    }

    /// <summary>
    /// Call fn(); return its (code, message). An unexpected SUCCESS raises, because an emulator accepting a
    /// lookup real AWS refuses is the strongest signal available.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call succeeded and returned {Py.Repr(result)}");
}
