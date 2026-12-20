// Translated from behavioral/s3/check_bucket_default_storage_class_reads_back_and_steers_later_writes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-default-storage-class-reads-back-and-steers-later-writes</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketDefaultStorageClassReadsBackAndSteersLaterWrites
{
    private const string Check = "bucket-default-storage-class-reads-back-and-steers-later-writes";

    private static Task Put(IAmazonS3 s3, string bucket, string key, S3StorageClass? storageClass = null) =>
        s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Encoding.UTF8.GetBytes(key)), StorageClass = storageClass });

    /// <summary>
    /// A new bucket's default storage class reads STANDARD; the class it is set to reads back and
    /// is the class of objects written later without the header, while objects already written keep theirs.
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-default-storage-class-reads-back-and-steers-later-writes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-dsc-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var initial = await S3Fidelity.DefaultStorageClass(s3, bucket);
        Ensure(initial == "STANDARD", $"a new bucket reported default class {Py.Repr(initial)}");

        await Put(s3, bucket, "before-change.txt");

        await S3Fidelity.SetDefaultStorageClass(s3, bucket, "INTELLIGENT_TIERING");
        var changed = await S3Fidelity.DefaultStorageClass(s3, bucket);
        Ensure(changed == "INTELLIGENT_TIERING", $"after setting INTELLIGENT_TIERING it read {Py.Repr(changed)}");

        await Put(s3, bucket, "after-change.txt");
        await Put(s3, bucket, "explicit-class.txt", S3StorageClass.Standard);

        await S3Fidelity.SetDefaultStorageClass(s3, bucket, "STANDARD");
        var reverted = await S3Fidelity.DefaultStorageClass(s3, bucket);
        Ensure(reverted == "STANDARD", $"after setting STANDARD back it read {Py.Repr(reverted)}");
        await Put(s3, bucket, "after-revert.txt");

        var listed = ((await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).S3Objects ?? [])
            .ToDictionary(o => o.Key, o => (object?)o.StorageClass?.Value, StringComparer.Ordinal);
        var expected = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["before-change.txt"] = "STANDARD",
            ["after-change.txt"] = "INTELLIGENT_TIERING",
            ["explicit-class.txt"] = "STANDARD",
            ["after-revert.txt"] = "STANDARD",
        };
        Ensure(Py.Equal(listed, expected), $"listed storage classes {Py.Repr(listed)}, expected {Py.Repr(expected)}");
        var head = await S3Fidelity.StoredStorageClass(s3, bucket, "after-change.txt");
        Ensure(head == "INTELLIGENT_TIERING", $"HeadObject reports {Py.Repr(head)} for the object written under the INTELLIGENT_TIERING default");
    }
}
