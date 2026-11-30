// Translated from behavioral/s3/check_s3_oc_create_bucket_object_ownership_header_round_trips_each_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-create-bucket-object-ownership-header-round-trips-each-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcCreateBucketObjectOwnershipHeaderRoundTripsEachValue
{
    /// <summary>
    /// CreateBucket's ObjectOwnership header lands as the bucket's single rule, for each of the three
    /// values. The x-amz-object-ownership HEADER comes back as the GetBucketOwnershipControls XML BODY;
    /// one bucket per value, so storing only the default fails two of them.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-create-bucket-object-ownership-header-round-trips-each-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var seen = new Dictionary<string, List<string?>>();
        foreach (var value in new[] { "BucketOwnerEnforced", "BucketOwnerPreferred", "ObjectWriter" })
        {
            var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-hdr-", r => r.ObjectOwnership = new ObjectOwnership(value));
            seen[value] = await S3Fidelity.OwnershipRules(s3, bucket);
        }

        Ensure(seen.Count == 3, $"expected three buckets, one per ObjectOwnership value; got {Py.Repr(seen)}");
        foreach (var (value, rules) in seen)
        {
            Ensure(
                rules.SequenceEqual([value]),
                $"CreateBucket(ObjectOwnership={Py.Repr(value)}) must read back as exactly [{Py.Repr(value)}]; got {Py.Repr(rules)}");
        }
    }
}
