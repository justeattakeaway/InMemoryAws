// Translated from behavioral/s3/check_create_bucket_with_an_unknown_location_type_rejected_and_bucket_not_created.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-bucket-with-an-unknown-location-type-rejected-and-bucket-not-created</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBucketWithAnUnknownLocationTypeRejectedAndBucketNotCreated
{
    private const string Check = "create-bucket-with-an-unknown-location-type-rejected-and-bucket-not-created";

    /// <summary>
    /// CreateBucket with a Location.Type outside its enum is refused and makes no bucket; the
    /// same request without the Location element then creates the bucket in the requested Region.
    /// </summary>
    [Test]
    [DisplayName("s3.create-bucket-with-an-unknown-location-type-rejected-and-bucket-not-created")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-cbloc-");
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        var bad = S3Fidelity.CreateBucketRequest(ctx, bucket, alwaysLocate: true);
        bad.PutBucketConfiguration.Location = new LocationInfo { Type = new LocationType("Region"), Name = ctx.Region };
        var got = await S3Fidelity.ErrorPair(() => s3.PutBucketAsync(bad), "the request was expected to fail but returned a response");
        (string?, string?) expected = ("MalformedXML",
            "The XML you provided was not well-formed or did not validate against our published schema");
        Ensure(got == expected, $"a Location.Type of 'Region' on CreateBucket answered {S3Fidelity.Repr(got)}");
        var status = await S3Fidelity.HeadBucketStatus(s3, bucket);
        Ensure(status == 404, $"after the refused create, HeadBucket answered HTTP {status}");

        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket, alwaysLocate: true));
        await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }); // bucket_exists: the bucket answers at once
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        var region = await S3Fidelity.BucketLocation(s3, bucket);
        Ensure(region == ctx.Region, $"the bucket made without Location reports region {Py.Repr(region)}");
    }
}
