// Translated from behavioral/s3/check_s3_csv_get_from_a_missing_bucket_rejected_no_such_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-from-a-missing-bucket-rejected-no-such-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetFromAMissingBucketRejectedNoSuchBucket
{
    private const string Check = "s3-csv-get-from-a-missing-bucket-rejected-no-such-bucket";

    /// <summary>
    /// A missing bucket's GetObject is 404 NoSuchBucket, with the exact message, even carrying a
    /// VersionId or Range that would otherwise draw their own rejection on a real bucket: the
    /// bucket-existence check runs before either is evaluated.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-from-a-missing-bucket-rejected-no-such-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-nsb-", tags: S3CsvEstate.CheckTag(Check));
        await S3CsvEstate.Seed(s3, bucket);
        var ctl = await S3CsvEstate.Read(s3.GetObjectAsync(bucket, S3CsvEstate.Key));
        Ensure(Py.Equal(ctl, (200, S3CsvEstate.Csv)), $"positive control: the seeded key must read; got {Py.Repr(ctl)}");

        var ghost = FidelityContext.UniqueName("sim2real-csv-ghost-");
        var got = await S3Fidelity.BotoError(() => s3.GetObjectAsync(ghost, S3CsvEstate.Key));
        Ensure(
            got == ("NoSuchBucket", 404, NoSuchBucketMessage),
            $"a missing bucket must be 404 NoSuchBucket with the exact message; got {Py.Repr(got)}");

        // A malformed VersionId alone draws 400 InvalidArgument, and a byte Range on an absent key
        // draws its own rejection, on a real bucket — but naming a missing bucket must still surface
        // as NoSuchBucket, because S3 resolves the bucket before either the version id or the range.
        got = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, ghost, S3CsvEstate.Key, r =>
        {
            r.VersionId = "not-a-real-version-id";
            r.ByteRange = new ByteRange("bytes=0-10");
        }));
        Ensure(
            got == ("NoSuchBucket", 404, NoSuchBucketMessage),
            $"a missing bucket must win over a malformed VersionId and a Range; got {Py.Repr(got)}");
    }

    private const string NoSuchBucketMessage = "The specified bucket does not exist";
}
