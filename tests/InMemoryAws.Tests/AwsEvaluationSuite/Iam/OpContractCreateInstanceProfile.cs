// Translated from behavioral/iam/check_op_contract_create_instance_profile.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-create-instance-profile</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractCreateInstanceProfile
{
    // A field, not a literal: the SDK's analyzer misreads the pattern a path must match.
    private static readonly string EntityPath = "/should-not-apply/";

    /// <summary>
    /// CreateInstanceProfile: success-path returns a profile created with an empty Roles list and default
    /// Path; error boundary is EntityAlreadyExistsException for a duplicate InstanceProfileName.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-create-instance-profile")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var profileName = FidelityContext.UniqueName("sim2real-ip-");
        var created = (await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = profileName })).InstanceProfile;
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName }));

        Ensure(
            created.InstanceProfileName == profileName,
            $"CreateInstanceProfile echoed InstanceProfileName={Py.Repr(created.InstanceProfileName)}, expected {Py.Repr(profileName)}");
        Ensure(created.Path == "/", $"expected default Path '/', got {Py.Repr(created.Path)}");
        Ensure(
            Py.Equal((created.Roles ?? []), Array.Empty<object>()),
            $"a freshly created instance profile must have no roles, got {Py.Repr((created.Roles ?? []))}");
        Ensure(
            created.Arn.EndsWith($":instance-profile/{profileName}", StringComparison.Ordinal),
            $"Arn {Py.Repr(created.Arn)} does not end with :instance-profile/{profileName}");

        var fetched = (await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName })).InstanceProfile;
        Ensure(
            fetched.InstanceProfileId == created.InstanceProfileId,
            $"GetInstanceProfile id {Py.Repr(fetched.InstanceProfileId)} != CreateInstanceProfile id {Py.Repr(created.InstanceProfileId)}");
        Ensure(
            Py.Equal((fetched.Roles ?? []), Array.Empty<object>()),
            $"GetInstanceProfile Roles should be empty, got {Py.Repr((fetched.Roles ?? []))}");

        // A different Path on the duplicate attempt: an upsert-style emulator that accepts the
        // duplicate as a silent update would leak through here even though the id equality check
        // above cannot detect it (the id never changes on an in-place update).
        var (code, message) = await Error(() => iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            Path = EntityPath,
        }));
        Ensure(code == "EntityAlreadyExists", $"expected EntityAlreadyExists for duplicate InstanceProfileName, got {code}");
        var expected = $"Instance Profile {profileName} already exists.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var unaffected = (await iam.GetInstanceProfileAsync(new GetInstanceProfileRequest { InstanceProfileName = profileName })).InstanceProfile;
        Ensure(
            unaffected.InstanceProfileId == created.InstanceProfileId,
            $"rejected duplicate create must not replace the original: id was {Py.Repr(created.InstanceProfileId)}, now {Py.Repr(unaffected.InstanceProfileId)}");
        Ensure(
            unaffected.Path == "/",
            $"rejected duplicate create (Path='/should-not-apply/') must not change the original's path: now {Py.Repr(unaffected.Path)}");
    }

    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");
}
