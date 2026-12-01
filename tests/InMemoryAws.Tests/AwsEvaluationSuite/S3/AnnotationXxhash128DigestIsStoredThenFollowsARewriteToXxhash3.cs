// Translated from behavioral/s3/check_annotation_xxhash128_digest_is_stored_then_follows_a_rewrite_to_xxhash3.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-xxhash128-digest-is-stored-then-follows-a-rewrite-to-xxhash3</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationXxhash128DigestIsStoredThenFollowsARewriteToXxhash3
{
    private const string Check = "annotation-xxhash128-digest-is-stored-then-follows-a-rewrite-to-xxhash3";
    private const string Name = "inference.labels";
    private static readonly byte[] Object = [.. Enumerable.Repeat("frame-0001 raw sensor capture\n"u8.ToArray(), 8).SelectMany(b => b)];

    /// <summary>
    /// An annotation written with an XXHASH128 digest returns that digest and its payload; rewriting it
    /// with XXHASH3 replaces both, and neither write changes the parent object's ETag.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-xxhash128-digest-is-stored-then-follows-a-rewrite-to-xxhash3")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annxx-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "captures/frame-0001.bin";
        var etag = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Object) })).ETag;

        var first = "{\"labels\": [\"vehicle\", \"pedestrian\"], \"model\": \"v1\"}"u8.ToArray();
        var firstDigest = S3Fidelity.AnnotationChecksum("XXHASH128", first);
        var put = await S3Fidelity.PutAnnotation(s3, bucket, key, Name, first, checksumAlgorithm: "XXHASH128", configure: r => r.ChecksumXXHASH128 = firstDigest);
        Ensure(
            put.ChecksumXXHASH128 == firstDigest,
            $"PutObjectAnnotation answered ChecksumXXHASH128 {Py.Repr(put.ChecksumXXHASH128)}, expected {Py.Repr(firstDigest)}");

        var (body, got) = await S3Fidelity.ReadAnnotation(s3, bucket, key, Name, checksumMode: true);
        Ensure(body.SequenceEqual(first), $"GetObjectAnnotation returned payload {Py.Repr(body)}, expected {Py.Repr(first)}");
        Ensure(
            got.ChecksumXXHASH128 == firstDigest,
            $"the stored annotation reports ChecksumXXHASH128 {Py.Repr(got.ChecksumXXHASH128)}, expected {Py.Repr(firstDigest)}");

        var second = "{\"labels\": [\"cyclist\"], \"model\": \"v2\", \"confidence\": 0.91}"u8.ToArray();
        var secondDigest = S3Fidelity.AnnotationChecksum("XXHASH3", second);
        await S3Fidelity.PutAnnotation(s3, bucket, key, Name, second, checksumAlgorithm: "XXHASH3", configure: r => r.ChecksumXXHASH3 = secondDigest);
        var (againBody, again) = await S3Fidelity.ReadAnnotation(s3, bucket, key, Name, checksumMode: true);
        Ensure(againBody.SequenceEqual(second), $"after the rewrite the payload is {Py.Repr(againBody)}, expected {Py.Repr(second)}");
        Ensure(
            again.ChecksumXXHASH3 == secondDigest,
            $"after the rewrite ChecksumXXHASH3 is {Py.Repr(again.ChecksumXXHASH3)}, expected {Py.Repr(secondDigest)}");
        Ensure(again.ChecksumXXHASH128 is null, $"the rewritten annotation still reports the old XXHASH128 {Py.Repr(again.ChecksumXXHASH128)}");

        var listed = (await S3Fidelity.ListAnnotations(s3, bucket, key)).Annotations ?? [];
        var entries = listed.Select(a => (a.AnnotationName, a.Size)).ToList();
        Ensure(
            entries.SequenceEqual([(Name, (long?)second.Length)]),
            $"ListObjectAnnotations shows {Py.Repr(entries.Select(e => new object?[] { e.AnnotationName, e.Size }).ToList())}, expected one entry of {second.Length} bytes");
        var head = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(head.ETag == etag, $"annotating changed the object's ETag from {Py.Repr(etag)} to {Py.Repr(head.ETag)}");
    }
}
