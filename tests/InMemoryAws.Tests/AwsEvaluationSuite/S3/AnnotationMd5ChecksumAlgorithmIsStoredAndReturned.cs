// Translated from behavioral/s3/check_annotation_md5_checksum_algorithm_is_stored_and_returned.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-md5-checksum-algorithm-is-stored-and-returned</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationMd5ChecksumAlgorithmIsStoredAndReturned
{
    private const string Check = "annotation-md5-checksum-algorithm-is-stored-and-returned";

    /// <summary>
    /// With ChecksumAlgorithm MD5, PutObjectAnnotation hashes the payload: an MD5 of other bytes is
    /// refused with 400 BadDigest and stores nothing; the true MD5 is stored and returned on read.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-md5-checksum-algorithm-is-stored-and-returned")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annmd5-");
        await S3Fidelity.TagBucket(s3, bucket, Check, key: "simparity-check");

        const string key = "catalog/item.txt";
        await s3.PutObjectAsync(new Amazon.S3.Model.PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "object body under annotation" });

        var payloads = new List<(string Name, byte[] Payload)>
        {
            ("review-notes", "{\"reviewer\": \"first\", \"score\": 4}"u8.ToArray()),
            ("lineage", "source=ingest; stage=normalised; rows=1200"u8.ToArray()),
        };
        var review = payloads[0].Payload;
        var wrong = S3Fidelity.AnnotationChecksum("MD5", [.. review, (byte)' ']);
        Ensure(wrong != S3Fidelity.AnnotationChecksum("MD5", review), "the altered payload's MD5 collided");
        var (code, message, status) = await S3Fidelity.RefusalWithStatus(
            () => S3Fidelity.PutAnnotation(s3, bucket, key, "review-notes", review, checksumAlgorithm: "MD5", configure: r => r.ChecksumMD5 = wrong),
            "PutObjectAnnotation with a wrong MD5 was accepted");
        Ensure(
            (status, code, message) == (400, "BadDigest", "The MD5 you specified did not match the calculated checksum."),
            $"an annotation with a mismatched MD5 drew ({status}, {Py.Repr(code)}, {Py.Repr(message)})");

        var names = S3Fidelity.AnnotationNames(await S3Fidelity.ListAnnotations(s3, bucket, key));
        Ensure(names.Count == 0, $"after the refused put ListObjectAnnotations named {Py.Repr(names)}");

        var sent = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, payload) in payloads)
        {
            var value = S3Fidelity.AnnotationChecksum("MD5", payload);
            var put = await S3Fidelity.PutAnnotation(s3, bucket, key, name, payload, checksumAlgorithm: "MD5", configure: r => r.ChecksumMD5 = value);
            var echoed = put.ChecksumMD5;
            Ensure(echoed == value, $"PutObjectAnnotation {Py.Repr(name)} echoed ChecksumMD5={Py.Repr(echoed)}, sent {Py.Repr(value)}");
            sent[name] = value;
        }

        foreach (var (name, payload) in payloads)
        {
            var (body, got) = await S3Fidelity.ReadAnnotation(s3, bucket, key, name, checksumMode: true);
            Ensure(body.SequenceEqual(payload), $"annotation {Py.Repr(name)} returned {Py.Repr(body)}, wrote {Py.Repr(payload)}");
            var stored = got.ChecksumMD5;
            Ensure(
                stored == sent[name],
                $"GetObjectAnnotation {Py.Repr(name)} returned ChecksumMD5={Py.Repr(stored)}, expected the MD5 of its payload {Py.Repr(sent[name])}");
            var defaultChecksum = got.ChecksumCRC64NVME;
            Ensure(defaultChecksum is null, $"annotation {Py.Repr(name)} written with MD5 also returned ChecksumCRC64NVME={Py.Repr(defaultChecksum)}");
        }
    }
}
