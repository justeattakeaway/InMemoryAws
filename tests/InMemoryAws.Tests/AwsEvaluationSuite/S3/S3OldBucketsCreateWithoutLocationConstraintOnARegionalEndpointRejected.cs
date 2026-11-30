// Translated from behavioral/s3/check_s3_old_buckets_create_without_location_constraint_on_a_regional_endpoint_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-create-without-location-constraint-on-a-regional-endpoint-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsCreateWithoutLocationConstraintOnARegionalEndpointRejected
{
    /// <summary>The exact message real AWS returns with this refusal.</summary>
    private const string UnspecifiedMsg =
        "The unspecified location constraint is incompatible for the region specific endpoint this "
        + "request was sent to.";

    /// <summary>
    /// CreateBucket with no LocationConstraint on a non-us-east-1 endpoint is
    /// IllegalLocationConstraintException (400) and creates nothing; the same name with the matching
    /// constraint then creates in that region.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-create-without-location-constraint-on-a-regional-endpoint-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var region = Regional(ctx);
        var s3 = ctx.S3Client(region);
        var name = FidelityContext.UniqueName("sim2real-scn-oldb-nl-");

        // Registered BEFORE the attempt: a target that wrongly accepts the create must not leak it, and the
        // positive control below creates this same name.
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name));
        var (code, status, message) = await S3Fidelity.BotoError(() => Create(s3, name, null));
        Ensure(
            (code, status) == ("IllegalLocationConstraintException", 400),
            $"CreateBucket with no LocationConstraint via {region} must be rejected "
            + $"IllegalLocationConstraintException/400; got {Py.Repr(code)}/{Py.Repr(status)}");
        Ensure(message == UnspecifiedMsg, $"the refusal must carry the exact message {Py.Repr(UnspecifiedMsg)}; got {Py.Repr(message)}");
        var listed = (await ListAll(s3, name)).Select(b => b.BucketName).ToList();
        Ensure(listed.Count == 0, $"the rejected create must not have made {Py.Repr(name)}; listing gave {Py.Repr(listed)}");

        await Create(s3, name, region);
        var after = await Poll(
            async () => (await ListAll(s3, name)).Select(b => b.BucketRegion).ToList(),
            r => r.Count == 1,
            timeoutS: 60.0,
            description: $"{name} lists");
        Ensure(after.SequenceEqual([region]), $"the positive control must create {Py.Repr(name)} in {Py.Repr(region)}; got {Py.Repr(after)}");
    }
}
