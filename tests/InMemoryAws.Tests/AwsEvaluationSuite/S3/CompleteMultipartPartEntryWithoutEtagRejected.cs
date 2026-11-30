// Translated from behavioral/s3/check_complete_multipart_part_entry_without_etag_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-part-entry-without-etag-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartPartEntryWithoutEtagRejected
{
    private const string Check = "complete-multipart-part-entry-without-etag-rejected";

    /// <summary>
    /// A CompleteMultipartUpload part entry that names its PartNumber but no ETag is refused
    /// MalformedXML; no object appears, the upload stays open, and the same entry with its ETag completes.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-part-entry-without-etag-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpu-noetag-");
        const string key = "ledger/batch-0001.bin";
        var payload = S3Fidelity.RepeatText("row-0001,credit,42\n", 64);
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, payload);
        var listed = await S3Fidelity.ListedParts(s3, bucket, key, uploadId);
        Ensure(listed.SequenceEqual([((int?)1, etag)]), $"before completion ListParts must show part 1 with its ETag; got {Py.Repr(listed)}");

        // The .NET SDK writes every part's ETag; the entry boto3 sends without one goes raw.
        var got = S3Fidelity.Refused(
            await S3Fidelity.CompleteRaw(ctx, bucket, key, uploadId, S3Fidelity.ManifestXml((1, null))),
            "the call was accepted where a refusal was expected");
        Ensure(
            got == ("MalformedXML", S3Fidelity.MalformedXmlMessage, 400),
            $"a part entry without an ETag must be refused MalformedXML/400 with S3's schema message; got {S3Fidelity.Repr(got)}");

        var head = await S3Fidelity.ErrorWithStatus(() => s3.GetObjectMetadataAsync(bucket, key), "the call was accepted where a refusal was expected");
        Ensure(head.Code == "404" && head.Status == 404, $"no object may exist after the refusal; HeadObject gave {S3Fidelity.Repr(head)}");
        var still = await S3Fidelity.ListedParts(s3, bucket, key, uploadId);
        Ensure(still.SequenceEqual([((int?)1, etag)]), $"the refused completion must leave part 1 in place; ListParts shows {Py.Repr(still)}");
        Ensure((await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, key)).Contains(uploadId), "the refused completion must leave the upload open");

        await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, etag));
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.AsSpan().SequenceEqual(payload), $"the completed object must hold the part's {payload.Length} bytes; read {body.Length}");
        var gone = await S3Fidelity.ErrorWithStatus(
            () => s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId }),
            "the call was accepted where a refusal was expected");
        Ensure(
            (gone.Code, gone.Message, gone.Status) == ("NoSuchUpload", S3Fidelity.NoSuchUploadMessage, 404),
            $"a completed upload must answer ListParts NoSuchUpload/404; got {S3Fidelity.Repr(gone)}");
    }
}
