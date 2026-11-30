// Translated from behavioral/s3/check_complete_multipart_upload_copied_part_without_etag_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-upload-copied-part-without-etag-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartUploadCopiedPartWithoutEtagRejected
{
    private const int Mib = 1024 * 1024;

    /// <summary>
    /// Completing an upload whose copied part is listed without the ETag UploadPartCopy returned
    /// is refused MalformedXML, no object appears, and the same list with that ETag completes.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-upload-copied-part-without-etag-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mpucopy-");
        const string sourceKey = "source/blob.bin";
        var source = new byte[6 * Mib];
        for (var i = 0; i < source.Length; i++)
        {
            source[i] = (byte)(((i * 7) + 3) % 251);
        }

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = sourceKey, InputStream = new MemoryStream(source) });
        const string destKey = "assembled/blob.bin";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = destKey })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, destKey, uploadId));
        var copied = await s3.CopyPartAsync(new CopyPartRequest
        {
            SourceBucket = bucket,
            SourceKey = sourceKey,
            DestinationBucket = bucket,
            DestinationKey = destKey,
            UploadId = uploadId,
            PartNumber = 1,
            FirstByte = 0,
            LastByte = (5 * Mib) - 1,
        });
        var copyEtag = copied.ETag;
        var tail = "tail-part-written-directly"u8.ToArray();
        var tailEtag = await S3Fidelity.UploadPartETag(s3, bucket, destKey, uploadId, 2, tail);

        // The .NET SDK writes every part's ETag; the entry boto3 sends without one goes raw.
        var answer = S3Fidelity.Refused(
            await S3Fidelity.CompleteRaw(ctx, bucket, destKey, uploadId, S3Fidelity.ManifestXml((1, null), (2, tailEtag))),
            "expected the completion to be refused, but it succeeded");
        var got = (answer.Code, answer.Message);
        Ensure(
            got == ("MalformedXML", S3Fidelity.MalformedXmlMessage),
            $"completion listing the copied part without its ETag answered {S3Fidelity.Repr(got)}, expected ('MalformedXML', {Py.Repr(S3Fidelity.MalformedXmlMessage)})");

        var listed = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = destKey })).KeyCount ?? 0;
        Ensure(listed == 0, $"the refused completion left {listed} object(s) at the destination key");
        var parts = await S3Fidelity.ListedParts(s3, bucket, destKey, uploadId);
        Ensure(
            parts.SequenceEqual([((int?)1, copyEtag), (2, tailEtag)]),
            $"after the refusal the upload lists parts {Py.Repr(parts)}, expected the copied part and the tail part with the ETags they were stored under");

        await S3Fidelity.Complete(s3, bucket, destKey, uploadId, S3Fidelity.Part(1, copyEtag), S3Fidelity.Part(2, tailEtag));
        var body = await S3Fidelity.GetBytes(s3, bucket, destKey);
        byte[] expected = [.. source.AsSpan(0, 5 * Mib), .. tail];
        var match = body.AsSpan().SequenceEqual(expected);
        Ensure(
            match,
            $"the completed object is {body.Length} bytes, expected {expected.Length}: the first 5 MiB of the source followed by the uploaded tail (match={Py.Repr(match)})");
    }
}
