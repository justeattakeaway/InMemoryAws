// Translated from behavioral/s3/check_annotation_put_with_a_wrong_xxhash3_digest_rejected_then_the_right_one_returned.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-put-with-a-wrong-xxhash3-digest-rejected-then-the-right-one-returned</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationPutWithAWrongXxhash3DigestRejectedThenTheRightOneReturned
{
    private const string Check = "annotation-put-with-a-wrong-xxhash3-digest-rejected-then-the-right-one-returned";
    private const string Label = "qa.review";

    private static readonly byte[] Parent = "batch 42: 118 widgets inspected, 3 rejected\n"u8.ToArray();
    private static readonly byte[] Note = "{\"reviewer\": \"line-b\", \"outcome\": \"pass\", \"rework\": 0}"u8.ToArray();

    private static string Xxh3(byte[] data) => S3Fidelity.AnnotationChecksum("XXHASH3", data);

    /// <summary>
    /// An annotation whose XXHASH3 digest does not match its payload is refused and nothing is stored;
    /// the same payload with its true XXH3-64 digest is accepted, and the put and a checksum-mode read
    /// both return that digest.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-put-with-a-wrong-xxhash3-digest-rejected-then-the-right-one-returned")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annxh3-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "lots/batch-42.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Parent) });

        var right = Xxh3(Note);
        var wrong = Xxh3([.. Note, (byte)' ']);
        Ensure(wrong != right, "the altered payload hashed to the same XXH3 digest");

        var (code, message, status) = await S3Fidelity.RefusalWithStatus(
            () => S3Fidelity.PutAnnotation(s3, bucket, key, Label, Note, checksumAlgorithm: "XXHASH3", configure: r => r.ChecksumXXHASH3 = wrong));
        Ensure(
            (code, message) == ("BadDigest", "The XXHASH3 you specified did not match the calculated checksum."),
            $"a mismatched XXHASH3 digest answered {S3Fidelity.Repr((code, message))}");
        Ensure(status == 400, $"the BadDigest refusal answered HTTP {status}, expected 400");

        var names = S3Fidelity.AnnotationNames(await S3Fidelity.ListAnnotations(s3, bucket, key));
        Ensure(names.Count == 0, $"the refused put still left annotations {Py.Repr(names)} on the object");

        var put = await S3Fidelity.PutAnnotation(s3, bucket, key, Label, Note, checksumAlgorithm: "XXHASH3", configure: r => r.ChecksumXXHASH3 = right);
        Ensure(
            put.ChecksumXXHASH3 == right,
            $"the accepted put returned ChecksumXXHASH3 {Py.Repr(put.ChecksumXXHASH3)}, expected the payload's XXH3-64 {Py.Repr(right)}");

        var (body, read) = await S3Fidelity.ReadAnnotation(s3, bucket, key, Label, checksumMode: true);
        Ensure(body.SequenceEqual(Note), $"the stored annotation reads back as {Py.Repr(body)}, expected {Py.Repr(Note)}");
        Ensure(read.ChecksumXXHASH3 == right, $"a checksum-mode read returned ChecksumXXHASH3 {Py.Repr(read.ChecksumXXHASH3)}, expected {Py.Repr(right)}");
        Ensure(Xxh3(body) == read.ChecksumXXHASH3, "the digest S3 reports does not hash the bytes it returned");
    }
}
