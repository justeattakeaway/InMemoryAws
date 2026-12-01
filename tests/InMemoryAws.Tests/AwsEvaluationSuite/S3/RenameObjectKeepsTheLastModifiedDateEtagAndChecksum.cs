// Translated from behavioral/s3/check_rename_object_keeps_the_last_modified_date_etag_and_checksum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.rename-object-keeps-the-last-modified-date-etag-and-checksum</summary>
[Category("AwsEvaluationSuite")]
public sealed class RenameObjectKeepsTheLastModifiedDateEtagAndChecksum
{
    /// <summary>Availability Zone IDs are the same in every account; a directory bucket's name carries one.</summary>
    private static readonly Dictionary<string, string> ZoneByRegion = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = "usw2-az1",
        ["us-east-1"] = "use1-az4",
    };

    private static readonly byte[] Body = System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("frame-0001 sensor readings\n", 200)));

    /// <summary>
    /// RenameObject moves a directory bucket object without rewriting it: the new key keeps the
    /// source's last-modified date, ETag, checksum and bytes, and the old key no longer resolves.
    /// </summary>
    [Test]
    [DisplayName("s3.rename-object-keeps-the-last-modified-date-etag-and-checksum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.ZonalDirectoryBucket(ctx, "sim2real-rnm-", ZoneByRegion);

        const string src = "incoming/frame-0001.dat";
        const string dst = "archive/frame-0001.dat";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = src, InputStream = new MemoryStream(Body), ChecksumAlgorithm = ChecksumAlgorithm.CRC32 });
        var before = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = src, ChecksumMode = ChecksumMode.ENABLED });

        // fixed-wait: last-modified has one-second resolution, so a rewrite after this would differ.
        await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        await s3.RenameObjectAsync(new RenameObjectRequest { BucketName = bucket, Key = dst, RenameSource = src });

        var crc32 = S3Fidelity.Crc32B64(Body);
        Ensure(before.ChecksumCRC32 == crc32, $"the source reports CRC32 {Py.Repr(before.ChecksumCRC32)}, its bytes give {Py.Repr(crc32)}");
        Ensure(before.LastModified is not null, $"the source reports last-modified {Py.Repr(before.LastModified)}");
        var etag = before.ETag;
        Ensure(etag is { Length: > 2 } && etag[0] == '"' && etag[^1] == '"', $"the source reports ETag {Py.Repr(etag)}");
        Ensure(before.ContentLength == Body.Length, $"the source reports {before.ContentLength} bytes, {Body.Length} were written");

        var after = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = dst, ChecksumMode = ChecksumMode.ENABLED });
        var changed = new Dictionary<string, object?>(StringComparer.Ordinal);
        void Compare(string field, object? b, object? a)
        {
            if (!Equals(b, a))
            {
                changed[field] = new List<object?> { b, a };
            }
        }

        Compare("LastModified", before.LastModified, after.LastModified);
        Compare("ETag", before.ETag, after.ETag);
        Compare("ChecksumCRC32", before.ChecksumCRC32, after.ChecksumCRC32);
        Compare("ContentLength", before.ContentLength, after.ContentLength);
        Compare("StorageClass", before.StorageClass?.Value, after.StorageClass?.Value);
        Ensure(changed.Count == 0, $"rename altered the object's metadata (before, after): {Py.Repr(changed)}");
        Ensure(after.StorageClass?.Value == "EXPRESS_ONEZONE", $"the renamed object reports storage class {Py.Repr(after.StorageClass?.Value)}");

        var body = await S3Fidelity.GetBytes(s3, bucket, dst);
        Ensure(body.SequenceEqual(Body), $"the renamed object holds {body.Length} bytes unlike the source's");
        var gone = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, src), "the old key still answers after the rename");
        Ensure(gone == ("NoSuchKey", "The specified key does not exist."), $"reading the old key after the rename was answered {S3Fidelity.Repr(gone)}");

        var listed = await S3Fidelity.SortedKeys(s3, bucket);
        Ensure(listed.SequenceEqual([dst]), $"after the rename the bucket lists {Py.Repr(listed)}, expected only {Py.Repr(dst)}");
    }
}
