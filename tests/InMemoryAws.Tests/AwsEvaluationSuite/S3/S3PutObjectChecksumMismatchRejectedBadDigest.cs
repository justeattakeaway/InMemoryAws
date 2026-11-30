// Translated from behavioral/s3/check_s3_put_object_checksum_mismatch_rejected_bad_digest.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-put-object-checksum-mismatch-rejected-bad-digest</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PutObjectChecksumMismatchRejectedBadDigest
{
    private const string Check = "s3-put-object-checksum-mismatch-rejected-bad-digest";
    private const string Unexpected = "the call succeeded; real AWS rejects it, so there is no error code";

    /// <summary>
    /// PutObject validates ChecksumSHA256 and Content-MD5 independently: either one mismatching the
    /// received bytes is BadDigest and stores nothing, even when the other declared digest is correct
    /// for those same bytes. Both correct together is accepted (the positive control).
    /// </summary>
    [Test]
    [DisplayName("s3.s3-put-object-checksum-mismatch-rejected-bad-digest")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "sim2real-scn-digest-", tags: [("sim2real-check", Check)]);
        var other = "Goodbye world!"u8.ToArray();
        var rightSha = Convert.ToBase64String(SHA256.HashData(Body));
        var rightMd5 = Convert.ToBase64String(MD5.HashData(Body));
        var wrongSha = Convert.ToBase64String(SHA256.HashData(other));
        var wrongMd5 = Convert.ToBase64String(MD5.HashData(other));

        var exc = await S3Fidelity.ClientError(() => Put(s3, bucket, Dir1 + "bad-sha.txt", Body, r => r.ChecksumSHA256 = wrongSha), Unexpected);
        Ensure(
            exc == ("BadDigest", "The SHA256 you specified did not match the calculated checksum."),
            $"a mismatching ChecksumSHA256 alone must be BadDigest with that message; got {Py.Repr(exc)}");

        exc = await S3Fidelity.ClientError(
            () => Put(s3, bucket, Dir1 + "sha-ok-md5-bad.txt", Body, r =>
            {
                r.ChecksumSHA256 = rightSha;
                r.MD5Digest = wrongMd5;
            }),
            Unexpected);
        Ensure(exc.Code == "BadDigest", $"a correct ChecksumSHA256 must not excuse a mismatching Content-MD5 on the same put; got {Py.Repr(exc)}");

        exc = await S3Fidelity.ClientError(
            () => Put(s3, bucket, Dir1 + "md5-ok-sha-bad.txt", Body, r =>
            {
                r.ChecksumSHA256 = wrongSha;
                r.MD5Digest = rightMd5;
            }),
            Unexpected);
        Ensure(exc.Code == "BadDigest", $"a correct Content-MD5 must not excuse a mismatching ChecksumSHA256 on the same put; got {Py.Repr(exc)}");

        var left = await ListAll(s3, bucket);
        Ensure(left.Count == 0, $"every rejected upload above must store nothing; the bucket lists {Py.Repr(Triples(left))}");

        var ok = await Put(s3, bucket, Dir1 + Leaf, Body, r =>
        {
            r.ChecksumSHA256 = rightSha;
            r.MD5Digest = rightMd5;
        });
        Ensure(ok.ChecksumSHA256 == rightSha, $"both digests correct together must be accepted; got {Py.Repr(ok.ChecksumSHA256)}");
        Ensure((await ListAll(s3, bucket)).Select(o => o.Key).SequenceEqual([Dir1 + Leaf]), "the control put must land");
    }
}
