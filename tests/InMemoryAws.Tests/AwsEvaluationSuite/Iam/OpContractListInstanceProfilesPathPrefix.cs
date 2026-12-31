// Translated from behavioral/iam/check_op_contract_list_instance_profiles_path_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.op-contract-listInstanceProfiles-path-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpContractListInstanceProfilesPathPrefix
{
    // A field, not a literal: the SDK's analyzer refuses the literal.
    private static readonly int RefusedMaxItems = 1001;

    /// <summary>
    /// PathPrefix filtering returns exactly the instance profile the check created; MaxItems=1001 is
    /// rejected server-side with the exact ValidationError message.
    /// </summary>
    [Test]
    [DisplayName("iam.op-contract-listInstanceProfiles-path-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var suffix = FidelityContext.UniqueName("sim2real-batch09-ip");
        var path = $"/{suffix}/";
        var profileName = $"{suffix}-profile";
        await iam.CreateInstanceProfileAsync(new CreateInstanceProfileRequest
        {
            InstanceProfileName = profileName,
            Path = path,
            Tags = [new Tag { Key = "sim2real-env", Value = "behavioral-test" }],
        });
        ctx.OnCleanup(() => iam.DeleteInstanceProfileAsync(new DeleteInstanceProfileRequest { InstanceProfileName = profileName }));

        var resp = await iam.ListInstanceProfilesAsync(new ListInstanceProfilesRequest { PathPrefix = path });
        var names = (resp.InstanceProfiles ?? []).Select(p => p.InstanceProfileName).ToList();
        Ensure(names.SequenceEqual([profileName]), $"expected exactly [{profileName}], got {Py.Repr(names)}");
        Ensure(Py.Equal(((resp.InstanceProfiles ?? [])[0].Roles ?? []), Array.Empty<object>()), "resp['InstanceProfiles'][0]['Roles'] == []");
        Ensure((resp.InstanceProfiles ?? [])[0].Path == path, "resp['InstanceProfiles'][0]['Path'] == path");

        // Error boundary: MaxItems above the documented valid maximum of 1000 is rejected by the
        // service as a ValidationError (not caught client-side by botocore's param validation).
        AmazonServiceException error = default!;
        try
        {
            await iam.ListInstanceProfilesAsync(new ListInstanceProfilesRequest { MaxItems = RefusedMaxItems });
            throw Fail("expected ValidationError for MaxItems=1001");
        }
        catch (AmazonServiceException exc)
        {
            error = exc;
        }

        Ensure(error.ErrorCode == "ValidationError", error.ErrorCode);
        var expected = "1 validation error detected: Value at 'maxItems' failed to satisfy constraint: Member must have value less than or equal to 1000";
        Ensure(error.Message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(error.Message)}");
    }
}
