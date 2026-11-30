// Translated from behavioral/s3/check_complete_multipart_if_none_match_with_an_etag_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-if-none-match-with-an-etag-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartIfNoneMatchWithAnEtagValueRejected
{
    private static readonly byte[] OnlyPart = "single-part payload for a conditionally completed upload"u8.ToArray();

    /// <summary>
    /// CompleteMultipartUpload's If-None-Match accepts only "*": an ETag value is refused as
    /// unimplemented, no object appears and the upload stays open, and "*" then completes it.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-if-none-match-with-an-etag-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-cmin-");
        const string key = "conditional/assembled.bin";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        var partEtag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, OnlyPart);

        // The error's Header member is read off the wire, which the .NET SDK doesn't surface.
        var answer = await S3Fidelity.CompleteRaw(
            ctx, bucket, key, uploadId, S3Fidelity.ManifestXml((1, partEtag)), new Dictionary<string, string> { ["If-None-Match"] = partEtag });
        Ensure(answer.Error is not null, "expected the completion to be refused, but it succeeded");
        var got = (answer.Status, answer.Member("Code"), answer.Member("Message"), answer.Member("Header"));
        var want = (501, "NotImplemented", "A header you provided implies functionality that is not implemented", "If-None-Match");
        Ensure(
            got == want,
            $"CompleteMultipartUpload with If-None-Match set to an ETag answered ({got.Status}, {Py.Repr(got.Item2)}, {Py.Repr(got.Item3)}, {Py.Repr(got.Item4)}), "
            + $"expected ({want.Item1}, {Py.Repr(want.Item2)}, {Py.Repr(want.Item3)}, {Py.Repr(want.Item4)})");

        var head = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key));
        Ensure(head is not null && (int)head.StatusCode == 404, "the refused completion created the object");
        var listed = await S3Fidelity.ListedParts(s3, bucket, key, uploadId);
        Ensure(
            listed.SequenceEqual([((int?)1, partEtag)]),
            $"after the refusal the upload listed parts {Py.Repr(listed)}, expected part 1 still open");

        // The same completion with the supported value succeeds on the still-open upload.
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = [S3Fidelity.Part(1, partEtag)],
            IfNoneMatch = "*",
        });
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.AsSpan().SequenceEqual(OnlyPart), $"the '*' completion stored {Py.Repr(body)}");
    }
}
