// Translated from behavioral/s3/check_ranged_get_with_checksum_mode_returns_the_range_without_the_object_checksum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.ranged-get-with-checksum-mode-returns-the-range-without-the-object-checksum</summary>
[Category("AwsEvaluationSuite")]
public sealed class RangedGetWithChecksumModeReturnsTheRangeWithoutTheObjectChecksum
{
    // 64 distinct bytes, so any off-by-one in the served range changes the slice.
    private static readonly byte[] Payload = [.. Enumerable.Range(32, 64).Select(i => (byte)i)];

    /// <summary>
    /// With ChecksumMode enabled, a full GET returns the stored SHA-256 of the bytes, while a
    /// ranged GET returns exactly the requested bytes and no object checksum.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity.html
    /// </summary>
    [Test]
    [DisplayName("s3.ranged-get-with-checksum-mode-returns-the-range-without-the-object-checksum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rgck-");
        const string key = "integrity/sample.bin";

        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Payload), ChecksumAlgorithm = ChecksumAlgorithm.SHA256 });
        var want = S3Fidelity.Sha256B64(Payload);
        Ensure(put.ChecksumSHA256 == want, $"PutObject stored SHA-256 {Py.Repr(put.ChecksumSHA256)}, expected {Py.Repr(want)}");

        using (var whole = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED }))
        {
            var wholeBody = await S3Fidelity.ReadBody(whole);
            Ensure(wholeBody.AsSpan().SequenceEqual(Payload), $"full GET returned {Py.Repr(wholeBody)}");
            Ensure(whole.ChecksumSHA256 == want, $"full GET with ChecksumMode returned SHA-256 {Py.Repr(whole.ChecksumSHA256)}, expected {Py.Repr(want)}");
        }

        using var ranged = await s3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = bucket,
            Key = key,
            ByteRange = new ByteRange(10, 19),
            ChecksumMode = ChecksumMode.ENABLED,
        });
        var status = (int)ranged.HttpStatusCode;
        var rangedBody = await S3Fidelity.ReadBody(ranged);
        Ensure(ranged.HttpStatusCode == HttpStatusCode.PartialContent, $"ranged GET answered HTTP {status}, expected 206");
        Ensure(rangedBody.AsSpan().SequenceEqual(Payload.AsSpan(10, 10)), $"ranged GET returned {Py.Repr(rangedBody)}, expected {Py.Repr(Payload[10..20])}");
        Ensure(ranged.ContentRange == $"bytes 10-19/{Payload.Length}", $"ranged GET Content-Range was {Py.Repr(ranged.ContentRange)}");
        var returned = S3Fidelity.AllChecksumMembers(ranged).Where(kv => kv.Key != "ChecksumType").OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        Ensure(
            returned.Count == 0,
            $"ranged GET with ChecksumMode returned checksum fields {Py.Repr(returned.Select(kv => kv.Key).ToList())} "
            + $"({Py.Repr(returned.Select(kv => kv.Value).ToList())}); expected none for a partial body");
    }
}
