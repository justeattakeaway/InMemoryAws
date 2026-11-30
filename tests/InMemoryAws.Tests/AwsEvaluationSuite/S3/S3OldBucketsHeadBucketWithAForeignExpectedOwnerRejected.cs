// Translated from behavioral/s3/check_s3_old_buckets_head_bucket_with_a_foreign_expected_owner_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-head-bucket-with-a-foreign-expected-owner-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsHeadBucketWithAForeignExpectedOwnerRejected
{
    private const string Check = "s3-old-buckets-head-bucket-with-a-foreign-expected-owner-rejected";

    /// <summary>A documentation account id that owns no bucket of this check.</summary>
    private const string ForeignAccount = "111122223333";

    /// <summary>
    /// HeadBucket with ExpectedBucketOwner naming another account is a bodiless 403 on a bucket that exists, and 200 with the real owner.
    ///
    /// The bucket-owner condition lets a caller confirm a bucket is its own before counting it.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-head-bucket-with-a-foreign-expected-owner-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var name = await NewBucket(ctx, "sim2real-scn-oldb-ebo-", ctx.Region, tagValue: Check);

        // Positive control: the owner's own account id passes the condition.
        var head = await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = name, ExpectedBucketOwner = ctx.Account });
        Ensure(
            ((int)head.HttpStatusCode, head.BucketRegion) == (200, ctx.Region),
            $"HeadBucket with the owner's account must answer 200 with BucketRegion {Py.Repr(ctx.Region)}; got "
            + $"{Py.Repr((int)head.HttpStatusCode)} / {Py.Repr(head.BucketRegion)}");

        var (code, status, message) = await S3Fidelity.BotoError(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = name, ExpectedBucketOwner = ForeignAccount }));
        Ensure(
            (code, message, status) == ("403", "Forbidden", 403),
            $"HeadBucket with a foreign ExpectedBucketOwner must be a bodiless 403; got {Py.Repr((code, message, status))}");

        // The same call without the condition still succeeds: only the owner check refused it.
        var plain = await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = name });
        Ensure((int)plain.HttpStatusCode == 200, $"HeadBucket without ExpectedBucketOwner must answer 200; got {Py.Repr((int)plain.HttpStatusCode)}");
    }
}
