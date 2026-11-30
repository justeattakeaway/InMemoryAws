// Translated from behavioral/s3/check_upload_part_with_a_malformed_content_md5_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-with-a-malformed-content-md5-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartWithAMalformedContentMd5Rejected
{
    private const string Check = "upload-part-with-a-malformed-content-md5-rejected";
    private const string Key = "telemetry/frames.bin";
    private static readonly byte[] PartBytes = S3Fidelity.RepeatText("sensor frame 7f: 21.5C 40%RH;", 40);

    /// <summary>
    /// UploadPart refuses a Content-MD5 that is not a Base64 128-bit digest and records no part;
    /// the same part under its true digest is kept and completes into an object holding its bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-with-a-malformed-content-md5-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-md5part-");

        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key, ChecksumAlgorithm = ChecksumAlgorithm.CRC32 })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, Key, uploadId));

        var digest = S3Fidelity.Md5(PartBytes);
        var malformed = new (string Label, string Value)[]
        {
            ("text outside the Base64 alphabet", "frame*digest*not*base64"),
            ("Base64 of only the first 8 digest bytes", Convert.ToBase64String(digest[..8])),
        };
        foreach (var (label, value) in malformed)
        {
            var got = await S3Fidelity.ErrorPair(
                () => s3.UploadPartAsync(Upload(bucket, uploadId, value)),
                "the request was accepted where a refusal was expected");
            var want = ("InvalidDigest", "The Content-MD5 you specified was invalid.");
            Ensure(got == want, $"UploadPart with Content-MD5 as {label} answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        }

        var before = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId })).Parts ?? [];
        Ensure(before.Count == 0, $"the refused part uploads were recorded: {Py.Repr(before.Select(p => p.PartNumber).ToList())}");

        var part = await s3.UploadPartAsync(Upload(bucket, uploadId, Convert.ToBase64String(digest)));
        Ensure(
            part.ETag == $"\"{Convert.ToHexStringLower(digest)}\"",
            $"UploadPart with the true digest answered ETag {Py.Repr(part.ETag)}, expected the part's MD5 {Py.Repr(Convert.ToHexStringLower(digest))}");
        var crc = S3Fidelity.Crc32B64(PartBytes);
        Ensure(part.ChecksumCRC32 == crc, $"UploadPart reported CRC32 {Py.Repr(part.ChecksumCRC32)}, the part's own CRC32 is {Py.Repr(crc)}");

        var after = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId })).Parts ?? [];
        var seen = after.Select(p => (p.PartNumber, p.ETag, p.Size)).ToList();
        Ensure(
            seen is [var only] && only == (1, part.ETag, PartBytes.Length),
            $"ListParts shows {Py.Repr(seen)}; expected only part 1 of {PartBytes.Length} bytes with its upload ETag");

        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = Key,
            UploadId = uploadId,
            PartETags = [new PartETag { PartNumber = 1, ETag = part.ETag, ChecksumCRC32 = part.ChecksumCRC32 }],
        });
        var composite = S3Fidelity.Md5Hex(digest);
        Ensure(done.ETag == $"\"{composite}-1\"", $"the completed upload's ETag is {Py.Repr(done.ETag)}, expected the one-part form {Py.Repr(composite)}-1");

        using var served = await s3.GetObjectAsync(bucket, Key);
        var body = await S3Fidelity.ReadBody(served);
        Ensure(body.AsSpan().SequenceEqual(PartBytes), $"GetObject served {body.Length} bytes that differ from the {PartBytes.Length}-byte part uploaded");
    }

    /// <summary><c>s3.upload_part(..., PartNumber=1, Body=_PART, ChecksumAlgorithm="CRC32", ContentMD5=contentMd5)</c>.</summary>
    private static UploadPartRequest Upload(string bucket, string uploadId, string contentMd5) => new()
    {
        BucketName = bucket,
        Key = Key,
        UploadId = uploadId,
        PartNumber = 1,
        InputStream = new MemoryStream(PartBytes),
        ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
        MD5Digest = contentMd5,
    };
}
