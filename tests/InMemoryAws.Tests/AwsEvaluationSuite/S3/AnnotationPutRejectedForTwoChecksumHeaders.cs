// Translated from behavioral/s3/check_annotation_put_rejected_for_two_checksum_headers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-put-rejected-for-two-checksum-headers</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationPutRejectedForTwoChecksumHeaders
{
    /// <summary>
    /// An annotation carries one payload checksum: a put sending CRC32 and SHA1 together is refused
    /// and stores nothing, though each of the two correct values alone is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-put-rejected-for-two-checksum-headers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-anntwo-");

        const string key = "builds/artifact.tar";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "artifact bytes" });
        var payload = "build 4182 passed the release gate"u8.ToArray();
        var crc32 = S3Fidelity.AnnotationChecksum("CRC32", payload);
        var sha1 = S3Fidelity.AnnotationChecksum("SHA1", payload);

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutAnnotation(s3, bucket, key, "gate", payload, configure: r =>
            {
                r.ChecksumCRC32 = crc32;
                r.ChecksumSHA1 = sha1;
            }),
            "the call was expected to be refused but succeeded");
        Ensure(
            got == ("InvalidRequest", "Expecting a single x-amz-checksum- header. Multiple checksum Types are not allowed."),
            $"two checksum headers were answered {S3Fidelity.Repr(got)}");

        var absent = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, key, "gate"), "the call was expected to be refused but succeeded");
        Ensure(absent == ("NoSuchAnnotation", "The specified annotation does not exist."), $"reading the refused annotation gave {S3Fidelity.Repr(absent)}");

        foreach (var (name, algorithm, value) in new[] { ("gate-crc32", "CRC32", crc32), ("gate-sha1", "SHA1", sha1) })
        {
            await S3Fidelity.PutAnnotation(s3, bucket, key, name, payload, configure: r => S3Fidelity.SetAnnotationChecksum(r, algorithm, value));
            var (body, stored) = await S3Fidelity.ReadAnnotation(s3, bucket, key, name, checksumMode: true);
            Ensure(body.SequenceEqual(payload), $"annotation {Py.Repr(name)} lost its payload");
            var member = S3Fidelity.AnnotationChecksumMember(stored, algorithm);
            Ensure(member == value, $"annotation {Py.Repr(name)} reports Checksum{algorithm}={Py.Repr(member)}, expected {Py.Repr(value)}");
        }

        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, key);
        Ensure(names.SequenceEqual(["gate-crc32", "gate-sha1"]), $"the object lists annotations {Py.Repr(names)}");
    }
}
