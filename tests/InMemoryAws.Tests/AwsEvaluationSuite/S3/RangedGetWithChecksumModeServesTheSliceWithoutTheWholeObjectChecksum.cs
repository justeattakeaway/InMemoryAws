// Translated from behavioral/s3/check_ranged_get_with_checksum_mode_serves_the_slice_without_the_whole_object_checksum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Net;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.ranged-get-with-checksum-mode-serves-the-slice-without-the-whole-object-checksum</summary>
[Category("AwsEvaluationSuite")]
public sealed class RangedGetWithChecksumModeServesTheSliceWithoutTheWholeObjectChecksum
{
    private const string Check = "ranged-get-with-checksum-mode-serves-the-slice-without-the-whole-object-checksum";
    private const string Key = "ledger/entries.dat";

    /// <summary>
    /// With checksum mode on, a full GET returns the stored SHA-256 of the body while a byte-range
    /// GET returns exactly the requested slice and no whole-object checksum it could not match.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity.html
    /// </summary>
    [Test]
    [DisplayName("s3.ranged-get-with-checksum-mode-serves-the-slice-without-the-whole-object-checksum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-rngck-");

        var body = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 400).Select(i => string.Create(CultureInfo.InvariantCulture, $"entry-{i:00000};"))));
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(body), ChecksumAlgorithm = ChecksumAlgorithm.SHA256 });
        var whole = S3Fidelity.Sha256B64(body);
        Ensure(put.ChecksumSHA256 == whole, $"PutObject reported ChecksumSHA256 {Py.Repr(put.ChecksumSHA256)}, expected {Py.Repr(whole)}");

        using (var full = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, ChecksumMode = ChecksumMode.ENABLED }))
        {
            var fullBody = await S3Fidelity.ReadBody(full);
            Ensure(fullBody.AsSpan().SequenceEqual(body), $"the full GET returned {fullBody.Length} bytes, expected {body.Length}");
            Ensure(full.ChecksumSHA256 == whole, $"the full GET carried ChecksumSHA256 {Py.Repr(full.ChecksumSHA256)}, expected {Py.Repr(whole)}");
        }

        const int first = 120;
        const int last = 359;
        using var part = await s3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            ByteRange = new ByteRange(first, last),
            ChecksumMode = ChecksumMode.ENABLED,
        });
        var status = (int)part.HttpStatusCode;
        var sliced = await S3Fidelity.ReadBody(part);
        Ensure(part.HttpStatusCode == HttpStatusCode.PartialContent, $"the ranged GET answered HTTP {status}, expected 206");
        Ensure(
            sliced.AsSpan().SequenceEqual(body.AsSpan(first, last - first + 1)),
            $"the ranged GET returned {Py.Repr(sliced.Take(40).ToArray())}..., expected {Py.Repr(body[first..(first + 40)])}...");
        var wantRange = $"bytes {first}-{last}/{body.Length}";
        Ensure(part.ContentRange == wantRange, $"ContentRange was {Py.Repr(part.ContentRange)}, expected {Py.Repr(wantRange)}");
        Ensure(string.IsNullOrEmpty(part.ChecksumSHA256), $"the ranged GET carried a whole-object ChecksumSHA256 {Py.Repr(part.ChecksumSHA256)}");
    }
}
