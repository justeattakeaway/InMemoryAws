// Translated from behavioral/s3/check_upload_part_copy_absent_source_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-absent-source-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyAbsentSourceKeyRejected
{
    private const string Present = "source/present.csv";
    private const string Absent = "source/never-uploaded.csv";
    private const string DestKey = "destination/assembled.csv";
    private const string NoSuchKeyMessage = "The specified key does not exist.";
    private static readonly byte[] Body = "id,amount\n1,10\n"u8.ToArray();

    /// <summary>
    /// An UploadPartCopy whose CopySource key does not exist is rejected with NoSuchKey, the
    /// multipart upload it targets survives the rejection with no part recorded, and copying the
    /// same part number from a key that DOES exist then completes the upload normally.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-absent-source-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-cp-");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Present, InputStream = new MemoryStream(Body) });

        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, DestKey)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, DestKey, uploadId));

        // Break exactly ONE thing: the source key for the part copy.
        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.CopyPart(s3, bucket, DestKey, uploadId, 1, Absent),
            "the call under test succeeded; real AWS rejects it, so accepting it is the finding");
        Ensure(
            got == ("NoSuchKey", NoSuchKeyMessage),
            $"UploadPartCopy from a key that does not exist returned {Py.Repr(got)}; real AWS returns {Py.Repr(("NoSuchKey", NoSuchKeyMessage))}");

        // The upload survives the rejection: it is still listed and in progress, not aborted.
        var inProgress = ((await s3.ListMultipartUploadsAsync(bucket)).MultipartUploads ?? []).Select(u => u.UploadId).ToHashSet();
        Ensure(
            inProgress.Contains(uploadId),
            $"a rejected UploadPartCopy tore down the multipart upload {Py.Repr(uploadId)}; it is no longer listed among {Py.Repr(inProgress.Order(StringComparer.Ordinal).ToList())}");

        // The part itself is absent: no part was recorded for the failed part number.
        var parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = DestKey, UploadId = uploadId })).Parts ?? [];
        Ensure(parts.Count == 0, $"a rejected UploadPartCopy recorded a part anyway: {Py.Repr(parts.Select(p => p.PartNumber).ToList())}");

        // Positive control IN THIS FILE: the SAME part number and upload, only the source key fixed,
        // copies and completes. Without this, an upload that rejects every part copy would also pass
        // above.
        var part = await S3Fidelity.CopyPart(s3, bucket, DestKey, uploadId, 1, Present);
        var etag = part.ETag;
        Ensure(!string.IsNullOrEmpty(etag), "UploadPartCopy against the present key returned no ETag");
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = DestKey, UploadId = uploadId, PartETags = [S3Fidelity.Part(1, etag)] });
        using var read = await s3.GetObjectAsync(bucket, DestKey);
        var stored = await S3Fidelity.ReadBody(read);
        Ensure(stored.AsSpan().SequenceEqual(Body), $"the assembled object's body is {Py.Repr(stored)}, expected {Py.Repr(Body)}");
    }
}
