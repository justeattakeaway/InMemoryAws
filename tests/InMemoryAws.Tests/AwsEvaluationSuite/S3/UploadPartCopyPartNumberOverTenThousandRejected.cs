// Translated from behavioral/s3/check_upload_part_copy_part_number_over_ten_thousand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-part-number-over-ten-thousand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyPartNumberOverTenThousandRejected
{
    private const string Check = "upload-part-copy-part-number-over-ten-thousand-rejected";
    private const string RangeMessage = "Part number must be an integer between 1 and 10000, inclusive";
    private static readonly byte[] SourceBytes = "bytes copied server-side into the last legal part slot of an upload\n"u8.ToArray();

    /// <summary>
    /// UploadPartCopy refuses part number 10001 and leaves the upload empty, while the same copy
    /// into part 10000 is stored and assembles into an object holding exactly the source bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/qfacts.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-part-number-over-ten-thousand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-pcopy-");

        const string sourceKey = "copy-source/original.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = sourceKey, InputStream = new MemoryStream(SourceBytes) });

        const string key = "copy-target/assembled.txt";
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, key)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, key, uploadId));

        var refused = await S3Fidelity.ErrorPair(() => S3Fidelity.CopyPart(s3, bucket, key, uploadId, 10001, sourceKey), "the call was expected to be refused");
        Ensure(
            refused == ("InvalidArgument", RangeMessage),
            $"copying into part 10001 answered {Py.Repr(refused)}, expected InvalidArgument with the part-number range message");
        var before = await ListedParts(s3, bucket, key, uploadId);
        Ensure(before.Count == 0, $"the refused copy left parts on the upload: {Py.Repr(before)}");

        var sourceMd5 = S3Fidelity.Md5Hex(SourceBytes);
        var copied = await S3Fidelity.CopyPart(s3, bucket, key, uploadId, 10000, sourceKey);
        var partEtag = copied.ETag;
        Ensure(partEtag == $"\"{sourceMd5}\"", $"part 10000 copy ETag was {Py.Repr(partEtag)}, expected the source MD5 {Py.Repr(sourceMd5)}");
        var after = await ListedParts(s3, bucket, key, uploadId);
        Ensure(
            after is [var only] && only == (10000, SourceBytes.Length, partEtag),
            $"after copying into part 10000 the upload lists {Py.Repr(after)}, expected only that part");

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartETags = [S3Fidelity.Part(10000, partEtag)] });
        using var obj = await s3.GetObjectAsync(bucket, key);
        var body = await S3Fidelity.ReadBody(obj);
        Ensure(body.AsSpan().SequenceEqual(SourceBytes), $"the assembled object holds {Py.Repr(body)}, not the source bytes");
        var composite = S3Fidelity.Md5Hex(Convert.FromHexString(sourceMd5));
        Ensure(obj.ETag == $"\"{composite}-1\"", $"assembled ETag {Py.Repr(obj.ETag)}, expected the one-part composite '\"{composite}-1\"'");
    }

    /// <summary><c>_listed_parts</c>: every part as (PartNumber, Size, ETag), following the part-number marker.</summary>
    private static async Task<List<(int?, long?, string)>> ListedParts(IAmazonS3 s3, string bucket, string key, string uploadId) =>
        [.. (await S3Fidelity.AllParts(s3, bucket, key, uploadId)).Select(p => (p.PartNumber, p.Size, p.ETag))];
}
