// Translated from behavioral/s3/check_annotation_put_with_a_wrong_xxhash64_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-put-with-a-wrong-xxhash64-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationPutWithAWrongXxhash64Rejected
{
    private const string Check = "annotation-put-with-a-wrong-xxhash64-rejected";
    private const string Name = "review-status";

    /// <summary>
    /// S3 recomputes an annotation's XXHASH64 and refuses a payload whose stated digest is another
    /// payload's, storing nothing; the same payload with its own digest is accepted and kept.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-put-with-a-wrong-xxhash64-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annbad-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "docs/contract.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "clause 1: the parties agree\n" });

        var payload = "{\"status\": \"approved\", \"reviewer\": \"team-a\"}"u8.ToArray();
        var decoy = "{\"status\": \"rejected\", \"reviewer\": \"team-a\"}"u8.ToArray();
        var wrong = S3Fidelity.AnnotationChecksum("XXHASH64", decoy);
        var right = S3Fidelity.AnnotationChecksum("XXHASH64", payload);
        Ensure(wrong != right, "the decoy payload hashed to the same XXHASH64 as the real one");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutAnnotation(s3, bucket, key, Name, payload, checksumAlgorithm: "XXHASH64", configure: r => r.ChecksumXXHASH64 = wrong),
            "the call was expected to be refused but succeeded");
        var want = ("BadDigest", "The XXHASH64 you specified did not match the calculated checksum.");
        Ensure(got == want, $"a mismatched XXHASH64 was answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");

        var absent = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, key, Name), "the call was expected to be refused but succeeded");
        Ensure(absent == ("NoSuchAnnotation", "The specified annotation does not exist."), $"after the refused write GetObjectAnnotation answered {S3Fidelity.Repr(absent)}");
        var listed = S3Fidelity.AnnotationNames(await S3Fidelity.ListAnnotations(s3, bucket, key));
        Ensure(listed.Count == 0, $"the refused write left annotations {Py.Repr(listed)}");

        await S3Fidelity.PutAnnotation(s3, bucket, key, Name, payload, checksumAlgorithm: "XXHASH64", configure: r => r.ChecksumXXHASH64 = right);
        var (body, kept) = await S3Fidelity.ReadAnnotation(s3, bucket, key, Name, checksumMode: true);
        Ensure(body.SequenceEqual(payload), $"the accepted annotation reads back {Py.Repr(body)}, expected {Py.Repr(payload)}");
        Ensure(
            kept.ChecksumXXHASH64 == right,
            $"the accepted annotation reports ChecksumXXHASH64 {Py.Repr(kept.ChecksumXXHASH64)}, expected {Py.Repr(right)}");
    }
}
