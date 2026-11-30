// Translated from behavioral/s3/check_abort_multipart_upload_empty_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.abort-multipart-upload-empty-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AbortMultipartUploadEmptyKeyRejected
{
    private const string Check = "abort-multipart-upload-empty-key-rejected";

    // The shortest key the model admits; the empty key is one character short of it.
    private const string Shortest = "k";

    /// <summary>
    /// AbortMultipartUpload needs a key of at least one character: an empty key is refused and
    /// the upload keeps its part, while the same abort under the one-character key ends it.
    /// </summary>
    [Test]
    [DisplayName("s3.abort-multipart-upload-empty-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpuabort-");

        // A stored object keeps the bucket non-empty whatever the empty-key request is taken for.
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "anchor.txt", ContentBody = "anchor" });
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Shortest })).UploadId;
        await S3Fidelity.UploadPartETag(s3, bucket, Shortest, uploadId, 1, S3Fidelity.Repeat('p', 1024));
        Ensure((await PartNumbers()).SequenceEqual([1]), "the uploaded part is not listed");

        // The SDK refuses an empty key before sending; the service's own answer is what is graded.
        var (status, code, message) = await S3Fidelity.Raw(ctx, "DELETE", $"{bucket}/?uploadId={Uri.EscapeDataString(uploadId)}");
        Ensure(status >= 300, "the abort was accepted instead of refused");
        Ensure(
            (code, message) == ("InvalidRequest", "A key must be specified"),
            $"an abort with an empty key must be refused with its exact error; got {S3Fidelity.Repr((code, message))}");
        Ensure((await PartNumbers()).SequenceEqual([1]), "the refused abort removed the upload's part");
        var anchor = await S3Fidelity.GetBytes(s3, bucket, "anchor.txt");
        Ensure(anchor.AsSpan().SequenceEqual("anchor"u8), $"the bucket's object changed after the refused abort: {Py.Repr(anchor)}");

        await s3.AbortMultipartUploadAsync(bucket, Shortest, uploadId);
        var gone = await S3Fidelity.ClientError(
            () => s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Shortest, UploadId = uploadId }),
            "the abort was accepted instead of refused");
        Ensure(
            gone == ("NoSuchUpload", "The specified upload does not exist. The upload ID may be invalid, or the upload may have been aborted or completed."),
            $"the upload aborted under its one-character key is still readable: {S3Fidelity.Repr(gone)}");

        async Task<List<int>> PartNumbers() =>
            [.. ((await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Shortest, UploadId = uploadId })).Parts ?? []).Select(p => p.PartNumber ?? 0)];
    }
}
