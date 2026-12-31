// Translated from behavioral/iam/check_op_contract_list_instance_profiles.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-list-instance-profiles</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListInstanceProfiles
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly string RefusedPathPrefix = "badpath";

    private const string PathPrefixMessage = "The specified value for pathPrefix is invalid. It must begin with the / character and contain only alphanumeric characters and/or / characters.";

    /// <summary>
    /// ListInstanceProfiles surfaces a freshly created profile; bad PathPrefix -&gt; ValidationError.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-list-instance-profiles")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var profileName = FidelityContext.UniqueName("sim2real-behav-ip-");
        var created = (await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest { InstanceProfileName = profileName })).InstanceProfile;
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName }));

        var profiles = await ListAll(iam);
        InstanceProfile? match = (profiles.Where(p => p.InstanceProfileName == profileName)).FirstOrDefault();
        Ensure(match is not null, $"{profileName} not found in ListInstanceProfiles output");
        Ensure(match!.Arn == created.Arn, $"expected Arn {created.Arn}, got {match!.Arn}");
        Ensure(
            match!.InstanceProfileId == created.InstanceProfileId,
            $"expected InstanceProfileId {created.InstanceProfileId}, got {match!.InstanceProfileId}");
        Ensure(
            Py.Equal((match!.Roles ?? []), Array.Empty<object>()),
            $"expected no roles on a freshly created profile, got {Py.Repr((match!.Roles ?? []))}");

        var (code, message) = await Error(() => iam.ListInstanceProfilesAsync(new ListInstanceProfilesRequest { PathPrefix = RefusedPathPrefix }));
        Ensure(code == "ValidationError", $"expected ValidationError, got {code}");
        Ensure(message == PathPrefixMessage, $"expected message {Py.Repr(PathPrefixMessage)}, got {Py.Repr(message)}");
    }

    private static async Task<List<InstanceProfile>> ListAll(AmazonIdentityManagementServiceClient iam)
    {
        List<InstanceProfile> items = [];
        string? marker = null;

        while (true)
        {
            var resp = !string.IsNullOrEmpty(marker) ? await iam.ListInstanceProfilesAsync(new ListInstanceProfilesRequest { Marker = marker }) : await iam.ListInstanceProfilesAsync(new ListInstanceProfilesRequest());
            items.AddRange((resp.InstanceProfiles ?? []));

            if (resp.IsTruncated != true)
            {
                break;
            }

            marker = resp.Marker;
        }

        return items;
    }

    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected the call to be rejected, but it succeeded with {Py.Repr(result)}");
}
