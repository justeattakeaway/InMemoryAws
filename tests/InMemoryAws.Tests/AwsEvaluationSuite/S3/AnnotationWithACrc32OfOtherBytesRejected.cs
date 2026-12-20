// Translated from behavioral/s3/check_annotation_with_a_crc32_of_other_bytes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-with-a-crc32-of-other-bytes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationWithACrc32OfOtherBytesRejected
{
    private const string Check = "annotation-with-a-crc32-of-other-bytes-rejected";

    /// <summary>
    /// S3 recomputes the CRC32 of an annotation payload: a CRC32 of different bytes is refused with
    /// BadDigest, no annotation lands and the object's ETag holds, and the true CRC32 is then stored.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-with-a-crc32-of-other-bytes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-anncrc-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "inbound/manifest-0007.json";
        var etag = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "{\"pallets\": 14, \"dock\": \"B\"}" })).ETag;

        var note = "inspected: seal intact, count verified"u8.ToArray();
        var decoy = "inspected: seal broken, count short"u8.ToArray();
        var (right, wrong) = (S3Fidelity.Crc32B64(note), S3Fidelity.Crc32B64(decoy));
        Ensure(right != wrong, $"the two payloads share the CRC32 {Py.Repr(right)}; choose other bytes");

        var dockLead = "dock lead"u8.ToArray();
        var reviewer = await S3Fidelity.PutAnnotation(s3, bucket, key, "reviewer", dockLead, configure: r => r.ChecksumCRC32 = S3Fidelity.Crc32B64(dockLead));
        Ensure(
            reviewer.ChecksumCRC32 == S3Fidelity.Crc32B64(dockLead),
            $"the control annotation answered ChecksumCRC32={Py.Repr(reviewer.ChecksumCRC32)}, expected {Py.Repr(S3Fidelity.Crc32B64(dockLead))}");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutAnnotation(s3, bucket, key, "inspection", note, configure: r => r.ChecksumCRC32 = wrong),
            "expected a refusal, the call returned a response");
        var want = ("BadDigest", "The CRC32 you specified did not match the calculated checksum.");
        Ensure(got == want, $"a payload sent with another payload's CRC32 was answered {S3Fidelity.Repr(got)}, want {S3Fidelity.Repr(want)}");

        var missing = await S3Fidelity.ErrorPair(
            () => S3Fidelity.GetAnnotation(s3, bucket, key, "inspection"),
            "expected a refusal, the call returned a response");
        var absent = ("NoSuchAnnotation", "The specified annotation does not exist.");
        Ensure(missing == absent, $"reading the refused annotation answered {S3Fidelity.Repr(missing)}, want {S3Fidelity.Repr(absent)}");
        var listed = await S3Fidelity.SortedAnnotationNames(s3, bucket, key);
        Ensure(listed.SequenceEqual(["reviewer"]), $"after the refusal the object lists annotations {Py.Repr(listed)}, want ['reviewer']");
        var head = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(head.ETag == etag, $"the object's ETag moved from {Py.Repr(etag)} to {Py.Repr(head.ETag)}");

        var accepted = await S3Fidelity.PutAnnotation(s3, bucket, key, "inspection", note, configure: r => r.ChecksumCRC32 = right);
        Ensure(accepted.ChecksumCRC32 == right, $"the corrected write answered ChecksumCRC32={Py.Repr(accepted.ChecksumCRC32)}, want {Py.Repr(right)}");
        var (body, stored) = await S3Fidelity.ReadAnnotation(s3, bucket, key, "inspection", checksumMode: true);
        Ensure(body.SequenceEqual(note), $"the stored annotation reads {Py.Repr(body)}, expected {Py.Repr(note)}");
        Ensure(stored.ChecksumCRC32 == right, $"the stored annotation reports ChecksumCRC32={Py.Repr(stored.ChecksumCRC32)}, want {Py.Repr(right)}");
    }
}
