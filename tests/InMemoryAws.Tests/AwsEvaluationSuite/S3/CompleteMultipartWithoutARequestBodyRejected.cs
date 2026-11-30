// Translated from behavioral/s3/check_complete_multipart_without_a_request_body_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-without-a-request-body-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartWithoutARequestBodyRejected
{
    private const string Check = "complete-multipart-without-a-request-body-rejected";
    private const string NeedsAPart = "You must specify at least one part";

    /// <summary>
    /// CompleteMultipartUpload sent with no part list at all is refused InvalidRequest ("You must
    /// specify at least one part"): the upload stays open with its part, and a request listing it completes.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-without-a-request-body-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpu-nobody-");
        const string key = "backups/node-a.tar";
        var blob = S3Fidelity.RepeatText("\0\u0001archive-block\u0002\u0003", 100);
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, blob);
        var open = await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, key);
        Ensure(open.SequenceEqual([uploadId]), $"the started upload must be listed as the key's only open upload; got {Py.Repr(open)}");

        // complete_multipart_upload with no MultipartUpload sends no body; the .NET SDK always writes one.
        var result = S3Fidelity.Refused(await S3Fidelity.CompleteRaw(ctx, bucket, key, uploadId, null), "S3 accepted the request");
        Ensure(
            result == ("InvalidRequest", NeedsAPart, 400),
            $"a completion with no part list must be refused InvalidRequest/400 {Py.Repr(NeedsAPart)}; got {S3Fidelity.Repr(result)}");
        var head = await S3Fidelity.ErrorWithStatus(() => s3.GetObjectMetadataAsync(bucket, key), "S3 accepted the request");
        Ensure((head.Code, head.Status) == ("404", 404), $"the key must stay absent after the refusal; HeadObject gave {S3Fidelity.Repr(head)}");
        Ensure((await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, key)).SequenceEqual([uploadId]), "the refused completion must leave the upload open");
        var parts = await S3Fidelity.ListedParts(s3, bucket, key, uploadId);
        Ensure(parts.SequenceEqual([((int?)1, etag)]), $"part 1 must still be held by the upload; ListParts gave {Py.Repr(parts)}");

        await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, etag));
        var got = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(got.AsSpan().SequenceEqual(blob), $"the completed object must hold the part's bytes; got {got.Length} bytes");
        Ensure((await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, key)).Count == 0, "a completed upload must no longer be listed as open");
    }
}
