// Translated from behavioral/s3/check_complete_multipart_empty_parts_list_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-empty-parts-list-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartEmptyPartsListRejected
{
    private const string Check = "complete-multipart-empty-parts-list-rejected";

    /// <summary>
    /// A CompleteMultipartUpload body whose part list holds no Part element is refused MalformedXML,
    /// leaves the key absent and the uploaded part intact; listing that part completes the object.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-empty-parts-list-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpu-empty-");
        const string key = "media/clip.raw";
        var chunk = new byte[256 * 16];
        for (var i = 0; i < chunk.Length; i++)
        {
            chunk[i] = (byte)(i % 256);
        }

        var uid = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uid));
        var tag = await S3Fidelity.UploadPartETag(s3, bucket, key, uid, 1, chunk);
        var parts = await S3Fidelity.ListedParts(s3, bucket, key, uid);
        Ensure(parts.Select(p => p.ETag).SequenceEqual([tag]), $"ListParts must show the one uploaded part; got {Py.Repr(parts)}");

        var answer = S3Fidelity.Refused(await S3Fidelity.CompleteRaw(ctx, bucket, key, uid, S3Fidelity.ManifestXml()));
        Ensure(
            answer == ("MalformedXML", S3Fidelity.MalformedXmlMessage, 400),
            $"an empty part list must be refused MalformedXML/400; got {S3Fidelity.Repr(answer)}");

        var missing = await S3Fidelity.ErrorWithStatus(() => s3.GetObjectAsync(bucket, key));
        Ensure(
            (missing.Code, missing.Message) == ("NoSuchKey", "The specified key does not exist.") && missing.Status == 404,
            $"the key must not exist after the refusal; GetObject gave {S3Fidelity.Repr(missing)}");
        var kept = await S3Fidelity.ListedPartSizes(s3, bucket, key, uid);
        Ensure(
            kept.SequenceEqual([((int?)1, tag, (long?)chunk.Length)]),
            $"the uploaded part must survive the refusal; ListParts gave {Py.Repr(kept)}");

        await S3Fidelity.Complete(s3, bucket, key, uid, S3Fidelity.Part(1, tag));
        var stored = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(stored.AsSpan().SequenceEqual(chunk), $"the completed object must be the part's bytes; got {stored.Length} bytes");
    }
}
