// Translated from behavioral/s3/check_s3_analytics_xacct_put_rejected_for_a_region_qualified_destination_arn.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-put-rejected-for-a-region-qualified-destination-arn</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctPutRejectedForARegionQualifiedDestinationArn
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>Put's refusal of a destination ARN that carries a region segment, as real S3 returns it.</summary>
    private static readonly (string?, string?) RegionQualifiedError = ("InvalidDestination", "Bucket ARN should not specify a region.");

    /// <summary>
    /// A destination ARN carrying a region segment is InvalidDestination — bucket ARNs are regionless.
    /// `arn:aws:s3:us-west-2::name` is well-formed as an ARN and wrong as a bucket ARN: an emulator that
    /// only checks for the `arn:aws:s3:` prefix accepts this one.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-put-rejected-for-a-region-qualified-destination-arn")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("rq");
        var qualified = "arn:aws:s3:" + ctx.Region + "::" + dest["arn:aws:s3:::".Length..];
        Ensure(qualified != dest, $"the region-qualified ARN must differ from {Py.Repr(dest)}");

        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("Qualified", qualified, account: Foreign)),
            "the call SUCCEEDED where real AWS rejects it");
        var got = (error.Code, error.Message);
        Ensure(
            got == RegionQualifiedError,
            $"a region-qualified destination ARN {Py.Repr(qualified)} must be rejected {Py.Repr(RegionQualifiedError)}; got {Py.Repr(got)}");
        var ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.Count == 0, $"the rejected write must store nothing; the bucket lists {Py.Repr(ids)}");

        // Positive control: the regionless form of the same ARN is accepted.
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("Regionless", dest, account: Foreign));
        ids = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(ids.SequenceEqual(["Regionless"]), $"the control write with a regionless ARN must be listed; got {Py.Repr(ids)}");
    }
}
