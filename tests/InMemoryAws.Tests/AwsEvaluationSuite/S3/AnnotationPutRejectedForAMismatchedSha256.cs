// Translated from behavioral/s3/check_annotation_put_rejected_for_a_mismatched_sha256.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-put-rejected-for-a-mismatched-sha256</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationPutRejectedForAMismatchedSha256
{
    /// <summary>
    /// S3 verifies an annotation payload against the SHA256 it is sent with: a digest of other bytes
    /// is refused with BadDigest and stores nothing, while the true digest of the same payload is kept.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-put-rejected-for-a-mismatched-sha256")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annbad-");

        const string key = "reports/q3.csv";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "region,total\nwest,12\n" });
        var payload = "approved by the finance reviewer"u8.ToArray();
        var sha256 = S3Fidelity.AnnotationChecksum("SHA256", payload);

        var control = await S3Fidelity.PutAnnotation(s3, bucket, key, "approval-copy", payload, configure: r => r.ChecksumSHA256 = sha256);
        Ensure(control.ChecksumSHA256 == sha256, $"the control annotation echoed ChecksumSHA256={Py.Repr(control.ChecksumSHA256)}");

        var wrong = S3Fidelity.AnnotationChecksum("SHA256", [.. payload, .. "."u8.ToArray()]);
        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutAnnotation(s3, bucket, key, "approval", payload, configure: r => r.ChecksumSHA256 = wrong),
            "the call was expected to be refused but succeeded");
        Ensure(
            got == ("BadDigest", "The SHA256 you specified did not match the calculated checksum."),
            $"a payload sent with the SHA256 of other bytes was answered {S3Fidelity.Repr(got)}");

        var absent = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, key, "approval"), "the call was expected to be refused but succeeded");
        Ensure(absent == ("NoSuchAnnotation", "The specified annotation does not exist."), $"reading the refused annotation gave {S3Fidelity.Repr(absent)}");
        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, key);
        Ensure(names.SequenceEqual(["approval-copy"]), $"after the refusal the object lists annotations {Py.Repr(names)}");

        await S3Fidelity.PutAnnotation(s3, bucket, key, "approval", payload, configure: r => r.ChecksumSHA256 = sha256);
        var (body, stored) = await S3Fidelity.ReadAnnotation(s3, bucket, key, "approval", checksumMode: true);
        Ensure(body.SequenceEqual(payload), $"the retried annotation returned {Py.Repr(body)}, expected {Py.Repr(payload)}");
        Ensure(stored.ChecksumSHA256 == sha256, $"the retried annotation reports ChecksumSHA256={Py.Repr(stored.ChecksumSHA256)}");
    }
}
