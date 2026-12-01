// Translated from behavioral/s3/check_upload_part_with_a_mismatched_xxhash3_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.IO.Hashing;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-with-a-mismatched-xxhash3-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartWithAMismatchedXxhash3Rejected
{
    private const string Check = "upload-part-with-a-mismatched-xxhash3-rejected";

    /// <summary>
    /// UploadPart whose ChecksumXXHASH3 is not the XXH3-64 of its bytes is refused with BadDigest
    /// and leaves the part slot empty; the same bytes with their true digest are stored and complete.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-with-a-mismatched-xxhash3-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpxxbad-");

        const string key = "telemetry/batch-0042.ndjson";
        var created = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.XXHASH3 });
        var uploadId = created.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, key, uploadId));

        var body = S3Fidelity.RepeatText("{\"sensor\": \"t-11\", \"reading\": 21.5}\n", 64);
        var wrong = Xxh3B64([.. body, .. "\n"u8]);
        var refusal = await FidelityContext.CaptureError(() => s3.UploadPartAsync(Upload(bucket, key, uploadId, body, wrong)));
        Ensure(refusal is not null, "a part sent with another payload's XXHASH3 was accepted, expected BadDigest");
        var got = (refusal.Code, refusal.Message);
        var want = ("BadDigest", "The XXHASH3 you specified did not match the calculated checksum.");
        Ensure(got == want, $"a part sent with another payload's XXHASH3 answered {Py.Repr(got)}, want {Py.Repr(want)}");

        var listed = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId })).Parts ?? [];
        Ensure(listed.Count == 0, $"the refused part was stored anyway: ListParts shows {Py.Repr(listed.Select(p => p.PartNumber).ToList())}");

        var right = Xxh3B64(body);
        var stored = await s3.UploadPartAsync(Upload(bucket, key, uploadId, body, right));
        Ensure(
            stored.ChecksumXXHASH3 == right,
            $"the part sent with its true digest returned ChecksumXXHASH3={Py.Repr(stored.ChecksumXXHASH3)}, want {Py.Repr(right)}");
        var parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId })).Parts ?? [];
        var seen = parts.Select(p => (p.PartNumber, p.ChecksumXXHASH3, p.Size)).ToList();
        Ensure(seen is [var only] && only == (1, right, body.Length), $"ListParts after the accepted part shows {Py.Repr(seen)}");

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = [new PartETag { PartNumber = 1, ETag = stored.ETag, ChecksumXXHASH3 = right }],
        });
        using var read = await s3.GetObjectAsync(bucket, key);
        var data = await S3Fidelity.ReadBody(read);
        Ensure(data.AsSpan().SequenceEqual(body), $"the completed object holds {data.Length} bytes, not the accepted part");
    }

    private static string Xxh3B64(byte[] data) => Convert.ToBase64String(XxHash3.Hash(data));

    /// <summary><c>s3.upload_part(..., PartNumber=1, Body=body, ChecksumXXHASH3=checksum)</c>.</summary>
    private static UploadPartRequest Upload(string bucket, string key, string uploadId, byte[] body, string checksum) => new()
    {
        BucketName = bucket,
        Key = key,
        UploadId = uploadId,
        PartNumber = 1,
        InputStream = new MemoryStream(body),
        ChecksumXXHASH3 = checksum,
    };
}
