// Translated from behavioral/s3/check_part_number_on_a_noncurrent_single_part_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.part-number-on-a-noncurrent-single-part-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartNumberOnANoncurrentSinglePartVersionRejected
{
    private const string Check = "part-number-on-a-noncurrent-single-part-version-rejected";
    private const int Lead = 5 * 1024 * 1024;
    private const int Trail = 777;

    /// <summary>
    /// Part 2 of a noncurrent single-part version is refused with 416 InvalidPartNumber, though
    /// the current multipart version of the same key serves its part 2.
    /// </summary>
    [Test]
    [DisplayName("s3.part-number-on-a-noncurrent-single-part-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-pnold-");
        const string key = "ledger.bin";
        await S3Fidelity.EnableVersioning(s3, bucket);

        var original = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("original ledger, one request\n", 40)));
        var older = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(original) })).VersionId;

        var lead = S3Fidelity.Repeat('L', Lead);
        byte[] trail = [.. Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("trailing-part:", Trail / 14))), .. S3Fidelity.Repeat('#', Trail % 14)];
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, key)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, key, uploadId));
        var parts = new List<PartETag>();
        foreach (var (n, body) in new[] { (1, lead), (2, trail) })
        {
            var etag = (await s3.UploadPartAsync(new UploadPartRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartNumber = n, InputStream = new MemoryStream(body) })).ETag;
            parts.Add(S3Fidelity.Part(n, etag));
        }

        var newer = (await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartETags = parts })).VersionId;
        Ensure(newer != older, "the multipart rewrite reported the older version's id as its own");

        using (var control = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = newer, PartNumber = 2 }))
        {
            var served = await S3Fidelity.ReadBody(control);
            Ensure(
                served.AsSpan().SequenceEqual(trail),
                $"part 2 of the current version addressed by its id returned {served.Length} bytes, expected the {trail.Length} uploaded as that part");
            Ensure(
                (control.PartsCount, control.VersionId == newer) == (2, true),
                $"the version-addressed part read reported PartsCount {Py.Repr(control.PartsCount)}, serving the addressed version: {Py.Repr(control.VersionId == newer)}");
        }

        // botocore keeps the error document's members (PartNumberRequested, ActualPartCount); the .NET SDK drops them.
        var err = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, key, $"versionId={Uri.EscapeDataString(older)}&partNumber=2");
        Ensure(err.Error is not null, $"the call was expected to be refused but returned {err.Status}");
        var got = (err.Status, err.Member("Code"), err.Member("Message"));
        Ensure(
            got == (416, "InvalidPartNumber", "The requested partnumber is not satisfiable"),
            $"part 2 of the noncurrent single-part version answered {Py.Repr(got)}");
        Ensure(
            (err.Member("PartNumberRequested"), err.Member("ActualPartCount")) == ("2", "1"),
            $"the refusal named PartNumberRequested={Py.Repr(err.Member("PartNumberRequested"))} and "
            + $"ActualPartCount={Py.Repr(err.Member("ActualPartCount"))}, expected '2' and the older version's '1'");

        using var kept = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = older });
        var keptBody = await S3Fidelity.ReadBody(kept);
        Ensure(
            keptBody.AsSpan().SequenceEqual(original),
            $"after the refused read the older version holds {keptBody.Length} bytes, expected {original.Length} unchanged");
    }
}
