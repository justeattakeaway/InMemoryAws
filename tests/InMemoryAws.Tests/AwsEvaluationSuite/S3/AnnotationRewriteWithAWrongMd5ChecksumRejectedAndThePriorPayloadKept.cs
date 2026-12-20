// Translated from behavioral/s3/check_annotation_rewrite_with_a_wrong_md5_checksum_rejected_and_the_prior_payload_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-rewrite-with-a-wrong-md5-checksum-rejected-and-the-prior-payload-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationRewriteWithAWrongMd5ChecksumRejectedAndThePriorPayloadKept
{
    private const string Check = "annotation-rewrite-with-a-wrong-md5-checksum-rejected-and-the-prior-payload-kept";

    private static string Md5B64(byte[] data) => S3Fidelity.AnnotationChecksum("MD5", data);

    /// <summary>
    /// Rewriting an annotation with ChecksumAlgorithm MD5 and the MD5 of other bytes is refused with
    /// BadDigest and leaves the earlier payload and its MD5 in place; the true MD5 then replaces it.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-rewrite-with-a-wrong-md5-checksum-rejected-and-the-prior-payload-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annmd5-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "scans/2048x1536/frame-42.raw";
        var body = Enumerable.Repeat(Enumerable.Range(0, 256).Select(i => (byte)i), 4).SelectMany(b => b).ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });

        var first = "status=queued; owner=imaging"u8.ToArray();
        var second = "status=classified; label=cloud-cover"u8.ToArray();
        var decoy = "status=classified; label=clear-sky"u8.ToArray();

        var v1 = await S3Fidelity.PutAnnotation(s3, bucket, key, "pipeline-state", first, checksumAlgorithm: "MD5", configure: r => r.ChecksumMD5 = Md5B64(first));
        Ensure(v1.ChecksumMD5 == Md5B64(first), $"the first write answered ChecksumMD5={Py.Repr(v1.ChecksumMD5)}, want {Py.Repr(Md5B64(first))}");

        var got = await S3Fidelity.Error(
            () => S3Fidelity.PutAnnotation(s3, bucket, key, "pipeline-state", second, checksumAlgorithm: "MD5", configure: r => r.ChecksumMD5 = Md5B64(decoy)),
            "expected a refusal, the call returned a response");
        const string algorithm = "MD5";
        var expected = ("BadDigest", $"The {algorithm} you specified did not match the calculated checksum.");
        Ensure(
            (got.Code, got.Message) == expected,
            $"a rewrite carrying the MD5 of other bytes was answered {S3Fidelity.Repr((got.Code, got.Message))}, want {S3Fidelity.Repr(expected)}");

        var (keptBody, kept) = await S3Fidelity.ReadAnnotation(s3, bucket, key, "pipeline-state", checksumMode: true);
        Ensure(keptBody.SequenceEqual(first), $"after the refused rewrite the annotation reads {Py.Repr(keptBody)}, want {Py.Repr(first)}");
        Ensure(kept.ChecksumMD5 == Md5B64(first), $"after the refused rewrite ChecksumMD5 is {Py.Repr(kept.ChecksumMD5)}, want {Py.Repr(Md5B64(first))}");

        var v2 = await S3Fidelity.PutAnnotation(s3, bucket, key, "pipeline-state", second, checksumAlgorithm: "MD5", configure: r => r.ChecksumMD5 = Md5B64(second));
        Ensure(v2.ChecksumMD5 == Md5B64(second), $"the corrected rewrite answered ChecksumMD5={Py.Repr(v2.ChecksumMD5)}, want {Py.Repr(Md5B64(second))}");
        var (nowBody, now) = await S3Fidelity.ReadAnnotation(s3, bucket, key, "pipeline-state", checksumMode: true);
        Ensure(nowBody.SequenceEqual(second), $"the corrected rewrite reads {Py.Repr(nowBody)}, want {Py.Repr(second)}");
        Ensure(now.ChecksumMD5 == Md5B64(second), $"the corrected rewrite reports ChecksumMD5={Py.Repr(now.ChecksumMD5)}, want {Py.Repr(Md5B64(second))}");
    }
}
