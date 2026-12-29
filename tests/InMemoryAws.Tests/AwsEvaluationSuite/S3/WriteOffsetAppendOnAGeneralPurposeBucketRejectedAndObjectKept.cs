// Translated from behavioral/s3/check_write_offset_append_on_a_general_purpose_bucket_rejected_and_object_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.write-offset-append-on-a-general-purpose-bucket-rejected-and-object-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class WriteOffsetAppendOnAGeneralPurposeBucketRejectedAndObjectKept
{
    private const string Check = "write-offset-append-on-a-general-purpose-bucket-rejected-and-object-kept";

    /// <summary>
    /// Appending with a write offset is an S3 Express One Zone feature: on a general purpose bucket
    /// it is refused both at the object's size and at 0 for a new key, and neither object changes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/directory-buckets-objects-append.html
    /// </summary>
    [Test]
    [DisplayName("s3.write-offset-append-on-a-general-purpose-bucket-rejected-and-object-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-gpappend-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "journal/day.log";
        var original = "entry one\n"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(original) });

        const string accepted = "the call was expected to be refused";
        var refused = await S3Fidelity.ErrorPair(() => S3Fidelity.Append(s3, bucket, key, "entry two\n"u8.ToArray(), original.Length), accepted);
        Ensure(
            refused == ("NotImplemented", "A header you provided implies functionality that is not implemented"),
            $"an append at the object's size on a general purpose bucket answered {S3Fidelity.Repr(refused)}");
        var kept = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(kept.SequenceEqual(original), $"after the refused append the object reads {Py.Repr(kept)}");

        const string fresh = "journal/new.log";
        var refused0 = await S3Fidelity.ErrorPair(() => S3Fidelity.Append(s3, bucket, fresh, "first"u8.ToArray(), 0), accepted);
        Ensure(refused0 == refused, $"an offset-0 append of a new key answered {S3Fidelity.Repr(refused0)}, not {S3Fidelity.Repr(refused)}");
        var absent = (await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, fresh), accepted)).Code;
        Ensure(absent == "NoSuchKey", $"the refused offset-0 append left the new key reading {Py.Repr(absent)}");

        // The same write without the offset header is an ordinary overwrite.
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream("entry two\n"u8.ToArray()) });
        var now = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(now.AsSpan().SequenceEqual("entry two\n"u8), $"a plain PutObject after the refusals left {Py.Repr(now)}");
        var listed = (await S3Fidelity.ListObjectEntries(s3, bucket)).Select(o => o.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(listed is [key], $"the bucket lists {Py.Repr(listed)}, expected only {Py.Repr(key)}");
    }
}
