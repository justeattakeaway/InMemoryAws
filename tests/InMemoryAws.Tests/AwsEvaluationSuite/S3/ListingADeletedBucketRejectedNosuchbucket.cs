// Translated from behavioral/s3/check_listing_a_deleted_bucket_rejected_nosuchbucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.listing-a-deleted-bucket-rejected-nosuchbucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListingADeletedBucketRejectedNosuchbucket
{
    private const string Missing = "The specified bucket does not exist";

    /// <summary>
    /// Once a bucket that listed a subdirectory is deleted, ListObjectsV2 and ListObjects on it are
    /// NoSuchBucket naming that bucket, never a stale or empty listing of its old contents.
    /// </summary>
    [Test]
    [DisplayName("s3.listing-a-deleted-bucket-rejected-nosuchbucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "documents/sample.txt", ContentBody = "Hello world!!." });
        var control = S3Listing.Prefixes(await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" }));
        Ensure(control.SequenceEqual(["documents/"]), $"positive control: the live bucket must list ['documents/'], got {Py.Repr(control)}");

        await s3.DeleteObjectAsync(bucket, "documents/sample.txt");
        await s3.DeleteBucketAsync(bucket);

        // botocore keeps the error document's BucketName; each refusal is read again off the wire for it.
        var err = await RefusedEventually(
            ctx,
            () => s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" }),
            $"{bucket}?list-type=2&delimiter=%2F",
            "ListObjectsV2 on the deleted bucket");
        Ensure(
            err == ("NoSuchBucket", Missing, bucket),
            $"ListObjectsV2 on the deleted bucket must be NoSuchBucket with {Py.Repr(Missing)} naming the bucket; got {Py.Repr(err)}");
        var errV1 = await RefusedEventually(
            ctx,
            () => s3.ListObjectsAsync(new ListObjectsRequest { BucketName = bucket, Delimiter = "/" }),
            $"{bucket}?delimiter=%2F",
            "ListObjects on the deleted bucket");
        Ensure(
            errV1 == ("NoSuchBucket", Missing, bucket),
            $"ListObjects on the deleted bucket must be NoSuchBucket with {Py.Repr(Missing)} naming the bucket; got {Py.Repr(errV1)}");
    }

    /// <summary><c>_refused_eventually(fn, what)</c>: (Code, Message, BucketName) once the call is refused.</summary>
    private static async Task<(string? Code, string? Message, string? BucketName)> RefusedEventually(
        FidelityContext ctx, Func<Task> call, string rawPath, string what, double budgetSeconds = 60.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var error = await FidelityContext.CaptureError(call);
            if (error is not null)
            {
                var bucketName = await S3CoreFidelity.RawErrorDetail(ctx, HttpMethod.Get, rawPath, null, "BucketName");
                return (error.Code, error.Message, bucketName);
            }

            if (clock.Elapsed.TotalSeconds >= budgetSeconds)
            {
                throw Fail($"{what} still answered {budgetSeconds}s after the delete");
            }

            await ctx.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
