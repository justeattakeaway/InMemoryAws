// Translated from behavioral/s3/check_part_number_read_follows_the_addressed_object_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.part-number-read-follows-the-addressed-object-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartNumberReadFollowsTheAddressedObjectVersion
{
    private const string Check = "part-number-read-follows-the-addressed-object-version";
    private const int HeadPart = 5 * 1024 * 1024;
    private const int TailPart = 1500;

    /// <summary>
    /// A part-number read is resolved against the version it addresses: a noncurrent multipart
    /// version still serves its second part, while the current single-part version has none.
    /// </summary>
    [Test]
    [DisplayName("s3.part-number-read-follows-the-addressed-object-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-pnver-");
        const string key = "report.bin";
        await S3Fidelity.EnableVersioning(s3, bucket);

        var headPart = S3Fidelity.Repeat('h', HeadPart);
        byte[] tailPart = [.. Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("tail-of-the-first-version.", TailPart / 26))), .. S3Fidelity.Repeat('!', TailPart % 26)];
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, key)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, key, uploadId));
        var parts = new List<PartETag>();
        foreach (var (n, body) in new[] { (1, headPart), (2, tailPart) })
        {
            var etag = (await s3.UploadPartAsync(new UploadPartRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartNumber = n, InputStream = new MemoryStream(body) })).ETag;
            parts.Add(S3Fidelity.Part(n, etag));
        }

        var first = (await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartETags = parts })).VersionId;

        var rewrite = "second version, written in one request\n"u8.ToArray();
        var second = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(rewrite) })).VersionId;
        Ensure(second != first, "the rewrite reported the multipart version's id as its own");

        using (var old = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = first, PartNumber = 2 }))
        {
            var data = await S3Fidelity.ReadBody(old);
            Ensure(
                data.AsSpan().SequenceEqual(tailPart),
                $"part 2 of the noncurrent version returned {data.Length} bytes starting {Py.Repr(data.Take(30).ToArray())}, "
                + $"expected the {tailPart.Length} bytes uploaded as that part");
            Ensure(
                (old.PartsCount, old.VersionId) == (2, first),
                $"the noncurrent part read reported PartsCount {Py.Repr(old.PartsCount)} and "
                + $"{(old.VersionId == first ? "the addressed" : "another")} version id");
            const int total = HeadPart + TailPart;
            Ensure(
                old.ContentRange == $"bytes {HeadPart}-{total - 1}/{total}",
                $"the noncurrent part read had Content-Range {Py.Repr(old.ContentRange)}, expected 'bytes {HeadPart}-{total - 1}/{total}'");
        }

        using (var current = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, PartNumber = 1 }))
        {
            var served = await S3Fidelity.ReadBody(current);
            Ensure(served.AsSpan().SequenceEqual(rewrite), $"part 1 of the current version returned {Py.Repr(served.Take(40).ToArray())}, expected the whole rewrite");
            Ensure(current.VersionId == second, "the current part read reported another version id");

            // PartsCount is returned only for an object uploaded as a multipart upload.
            Ensure(current.PartsCount is null, $"the single-part current version reported PartsCount {Py.Repr(current.PartsCount)}");
        }

        // botocore keeps the error document's members (ActualPartCount); the .NET SDK drops them.
        var err = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, key, "partNumber=2");
        Ensure(err.Error is not null, $"the call was expected to be refused but returned {err.Status}");
        var got = (err.Status, err.Member("Code"), err.Member("Message"));
        Ensure(
            got == (416, "InvalidPartNumber", "The requested partnumber is not satisfiable"),
            $"part 2 of the single-part current version answered {Py.Repr(got)}");
        Ensure(err.Member("ActualPartCount") == "1", $"the refusal counted {Py.Repr(err.Member("ActualPartCount"))} parts, expected the current '1'");
    }
}
