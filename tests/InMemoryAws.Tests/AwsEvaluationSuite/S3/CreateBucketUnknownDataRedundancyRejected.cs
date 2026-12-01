// Translated from behavioral/s3/check_create_bucket_unknown_data_redundancy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-bucket-unknown-data-redundancy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBucketUnknownDataRedundancyRejected
{
    private const string Check = "create-bucket-unknown-data-redundancy-rejected";

    private static readonly (string? Code, string? Message) Schema = ("MalformedXML",
        "The XML you provided was not well-formed or did not validate against our published schema");

    /// <summary>
    /// A bucket DataRedundancy outside SingleAvailabilityZone and SingleLocalZone fails schema
    /// validation and creates no bucket; the same name then creates without that member.
    /// </summary>
    [Test]
    [DisplayName("s3.create-bucket-unknown-data-redundancy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-dredund-");
        // Registered first: if the bad create is wrongly accepted, the bucket still goes away.
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        var bad = S3Fidelity.CreateBucketRequest(ctx, bucket, alwaysLocate: true);
        bad.PutBucketConfiguration.BucketInfo = new BucketInfo { DataRedundancy = new DataRedundancy("TripleRegion") };
        var got = await S3Fidelity.ErrorPair(() => s3.PutBucketAsync(bad), "the call was expected to be refused but returned a response");
        Ensure(got == Schema, $"DataRedundancy TripleRegion gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Schema)}");

        var status = await S3Fidelity.HeadBucketStatus(s3, bucket);
        Ensure(status == 404, $"HeadBucket after the refused create answered {status}, expected 404");

        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket, alwaysLocate: true));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        status = await S3Fidelity.HeadBucketStatus(s3, bucket);
        Ensure(status == 200, $"HeadBucket after the plain create answered {status}, expected 200");
        var where = await S3Fidelity.BucketLocation(s3, bucket);
        Ensure(where == ctx.Region, $"the created bucket reports location {Py.Repr(where)}, expected {Py.Repr(ctx.Region)}");
    }
}
