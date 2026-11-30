// Translated from behavioral/s3/check_complete_multipart_upload_with_an_overwritten_part_etag_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-upload-with-an-overwritten-part-etag-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartUploadWithAnOverwrittenPartEtagRejected
{
    private const string Check = "complete-multipart-upload-with-an-overwritten-part-etag-rejected";
    private const int PartBytes = 5 * 1024 * 1024;

    /// <summary>
    /// Once a part number is uploaded again, the ETag of its replaced bytes no longer completes the
    /// upload: InvalidPart, no object, the upload stays open, and the current ETag then completes it.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-upload-with-an-overwritten-part-etag-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpstale-");
        const string key = "staged/report.bin";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var earlier = S3Fidelity.Repeat('\x5a', PartBytes);
        var current = S3Fidelity.Repeat('\x33', PartBytes);
        var closing = S3Fidelity.RepeatText("closing part\n", 9);
        var staleTag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, earlier);
        var freshTag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, current);
        var closingTag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 2, closing);
        Ensure(staleTag != freshTag, $"both uploads of part 1 returned ETag {Py.Repr(staleTag)}");

        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, staleTag), S3Fidelity.Part(2, closingTag)),
            "the call was expected to be refused but returned");
        Ensure(
            got == ("InvalidPart", "One or more of the specified parts could not be found.  The part may not have been uploaded, or the specified entity tag may not match the part's entity tag."),
            $"completing with the replaced ETag gave {S3Fidelity.Repr(got)}");
        var listed = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = key })).S3Objects ?? [];
        Ensure(listed.Count == 0, $"the refused completion left {listed.Count} object(s) under the key");
        var still = await S3Fidelity.ListedParts(s3, bucket, key, uploadId);
        Ensure(still.SequenceEqual([((int?)1, freshTag), (2, closingTag)]), $"after the refusal ListParts shows {Py.Repr(still)}, expected the current parts");

        var done = await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, freshTag), S3Fidelity.Part(2, closingTag));
        var joined = S3Fidelity.Md5Hex([.. S3Fidelity.Md5(current), .. S3Fidelity.Md5(closing)]);
        Ensure(done.ETag == $"\"{joined}-2\"", $"completion ETag {Py.Repr(done.ETag)}");
        var data = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(
            data.AsSpan().SequenceEqual([.. current, .. closing]),
            $"the object is {data.Length} bytes and differs from the current part 1 plus part 2");
    }
}
