// Translated from behavioral/s3/check_s3_csv_copy_of_a_multipart_csv_is_a_single_part_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-copy-of-a-multipart-csv-is-a-single-part-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvCopyOfAMultipartCsvIsASinglePartObject
{
    private const string Check = "s3-csv-copy-of-a-multipart-csv-is-a-single-part-object";

    /// <summary>
    /// CopyObject of a two-part CSV writes a single-part object: its ETag is the MD5 of the bytes,
    /// PartNumber=2 on it is InvalidPartNumber, and PartNumber=1 returns the whole copy.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_Object.html
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-copy-of-a-multipart-csv-is-a-single-part-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-csv-mpu-");
        const string key = "big.csv";
        const string copy = "big-copy.csv";
        byte[] part1 = [.. "Name,Age,City\n"u8, .. S3Fidelity.RepeatText("Ann,1,Oslo\n", (5 * 1024 * 1024 / 11) + 1)];
        var part2 = S3Fidelity.RepeatText("Ben,2,Rome\n", 3);
        byte[] whole = [.. part1, .. part2];
        var total = whole.Length;
        var up = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ContentType = "text/csv" })).UploadId;
        var etags = new List<string>();
        foreach (var (i, b) in new[] { (1, part1), (2, part2) })
        {
            etags.Add((await s3.UploadPartAsync(new UploadPartRequest { BucketName = bucket, Key = key, UploadId = up, PartNumber = i, InputStream = new MemoryStream(b) })).ETag);
        }

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = up,
            PartETags = [.. etags.Select((e, i) => S3Fidelity.Part(i + 1, e))],
        });

        // Control: the source keeps its two-part framing.
        var src = await S3Fidelity.HeadObject(s3, bucket, key, r => r.PartNumber = 1);
        var framing = (src.PartsCount, src.ETag.Trim('"').EndsWith("-2", StringComparison.Ordinal));
        Ensure(framing == (2, true), $"the source must be a two-part object with a -2 ETag; got {Py.Repr(framing)}");

        var copied = await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = key, DestinationBucket = bucket, DestinationKey = copy });
        var md5 = $"\"{S3Fidelity.Md5Hex(whole)}\"";
        Ensure(copied.ETag == md5, $"a copied SSE-S3 object's ETag is the MD5 of its bytes {md5}; got {Py.Repr(copied.ETag)}");
        using (var got = await s3.GetObjectAsync(bucket, copy))
        {
            var body = await S3Fidelity.ReadBody(got);
            Ensure(
                (body.Length, S3Fidelity.Md5Hex(body)) == (total, S3Fidelity.Md5Hex(whole)),
                $"the copy must hold the source's {total} bytes; got {body.Length} bytes");
        }

        var err = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, copy, r => r.PartNumber = 2), "the call succeeded where AWS refuses it");
        var want = ("InvalidPartNumber", 416, "The requested partnumber is not satisfiable");
        Ensure(err == want, $"PartNumber=2 on the single-part copy must be {Py.Repr(want)}; got {Py.Repr(err)}");
        using var one = await S3Fidelity.GetObject(s3, bucket, copy, r => r.PartNumber = 1);
        var shape = (one.ContentLength, one.ContentRange, one.ETag);
        Ensure(
            shape == (total, $"bytes 0-{total - 1}/{total}", md5),
            $"PartNumber=1 on the copy must return the whole object as its only part; got {Py.Repr(shape)}");
        await S3Fidelity.ReadBody(one);
    }
}
