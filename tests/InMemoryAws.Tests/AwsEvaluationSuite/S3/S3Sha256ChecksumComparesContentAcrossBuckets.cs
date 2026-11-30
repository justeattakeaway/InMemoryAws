// Translated from behavioral/s3/check_s3_sha256_checksum_compares_content_across_buckets.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-sha256-checksum-compares-content-across-buckets</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3Sha256ChecksumComparesContentAcrossBuckets
{
    private const string Check = "s3-sha256-checksum-compares-content-across-buckets";

    /// <summary>
    /// A SHA-256 checksum requested at upload is the same in two buckets with different encryption.
    /// HeadObject(ChecksumMode=ENABLED) returns it identically under SSE-S3 and SSE-KMS: the digest
    /// is a property of the bytes, not of how each bucket encrypts them at rest.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-sha256-checksum-compares-content-across-buckets")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        (string, string)[] tags = [("simparity-check", Check)];
        var b1 = await Bucket(ctx, "sim2real-scn-sha1-", tags: tags, sse: "AES256");
        var b2 = await Bucket(ctx, "sim2real-scn-sha2-", tags: tags, sse: "aws:kms");
        var want = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Body));

        var heads = new List<GetObjectMetadataResponse>();
        foreach (var (bucket, key) in new[] { (b1, Dir1 + Leaf), (b2, Dir2 + Leaf) })
        {
            var put = await Put(s3, bucket, key, Body, r => r.ChecksumAlgorithm = ChecksumAlgorithm.SHA256);
            Ensure(put.ChecksumSHA256 == want, $"PutObject must echo the SHA-256 {Py.Repr(want)}; got {Py.Repr(put.ChecksumSHA256)}");
            var head = await S3Fidelity.HeadObject(s3, bucket, key, r => r.ChecksumMode = ChecksumMode.ENABLED);
            Ensure(head.ContentLength == 14, $"{bucket}/{key} is {Py.Repr(head.ContentLength)} bytes");
            heads.Add(head);
        }

        var sse = heads.Select(h => h.ServerSideEncryptionMethod?.Value).ToList();
        Ensure(
            Py.Equal(sse, new[] { "AES256", "aws:kms" }),
            $"the two buckets must store the object under DIFFERENT encryption, or the checksum match below proves nothing; got {Py.Repr(sse)}");
        var got = heads.Select(h => h.ChecksumSHA256).ToList();
        Ensure(
            Py.Equal(got, new[] { want, want }),
            $"HeadObject(ChecksumMode=ENABLED) must return the stored SHA-256 {Py.Repr(want)} in both buckets despite the different encryption; got {Py.Repr(got)}");
    }
}
