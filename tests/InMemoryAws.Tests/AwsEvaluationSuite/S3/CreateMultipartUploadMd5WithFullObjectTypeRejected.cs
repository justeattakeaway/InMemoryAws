// Translated from behavioral/s3/check_create_multipart_upload_md5_with_full_object_type_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-multipart-upload-md5-with-full-object-type-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateMultipartUploadMd5WithFullObjectTypeRejected
{
    /// <summary>
    /// MD5 supports only the COMPOSITE checksum type, so a multipart upload asking for MD5 as
    /// FULL_OBJECT is refused and opens nothing, while MD5 COMPOSITE and CRC32 FULL_OBJECT both open.
    /// </summary>
    [Test]
    [DisplayName("s3.create-multipart-upload-md5-with-full-object-type-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-md5full-");

        const string refusedKey = "md5-full/object.bin";
        var got = await S3Fidelity.ErrorWithStatus(
            () => Start(refusedKey, ChecksumAlgorithm.MD5, ChecksumType.FULL_OBJECT),
            "CreateMultipartUpload was expected to be refused but succeeded");
        var want = ("InvalidRequest", "The FULL_OBJECT checksum type cannot be used with the md5 checksum algorithm.", 400);
        Ensure(
            (got.Code, got.Message, got.Status) == want,
            $"CreateMultipartUpload MD5 + FULL_OBJECT answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");
        var left = await OpenUploads(refusedKey);
        Ensure(left.Count == 0, $"the refused request left uploads open: {Py.Repr(left)}");

        var composite = await Start("md5-composite/object.bin", ChecksumAlgorithm.MD5, ChecksumType.COMPOSITE);
        Ensure(
            (composite.ChecksumAlgorithm?.Value, composite.ChecksumType?.Value) == ("MD5", "COMPOSITE"),
            $"MD5 + COMPOSITE opened with {Py.Repr(composite.ChecksumAlgorithm?.Value)}/{Py.Repr(composite.ChecksumType?.Value)}");
        var full = await Start("crc32-full/object.bin", ChecksumAlgorithm.CRC32, ChecksumType.FULL_OBJECT);
        Ensure(
            (full.ChecksumAlgorithm?.Value, full.ChecksumType?.Value) == ("CRC32", "FULL_OBJECT"),
            $"CRC32 + FULL_OBJECT opened with {Py.Repr(full.ChecksumAlgorithm?.Value)}/{Py.Repr(full.ChecksumType?.Value)}");
        var opened = (await OpenUploads(string.Empty)).Order().ToList();
        Ensure(
            opened.SequenceEqual([("crc32-full/object.bin", "CRC32", "FULL_OBJECT"), ("md5-composite/object.bin", "MD5", "COMPOSITE")]),
            $"ListMultipartUploads shows {Py.Repr(opened)}, expected exactly the two accepted uploads");

        async Task<InitiateMultipartUploadResponse> Start(string key, ChecksumAlgorithm algorithm, ChecksumType type)
        {
            var created = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
            {
                BucketName = bucket,
                Key = key,
                ChecksumAlgorithm = algorithm,
                ChecksumType = type,
            });
            ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, created.UploadId));
            return created;
        }

        async Task<List<(string? Key, string? Algorithm, string? Type)>> OpenUploads(string prefix)
        {
            var listed = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = prefix });
            return [.. (listed.MultipartUploads ?? []).Select(u => (u.Key, u.ChecksumAlgorithm?.Value, u.ChecksumType?.Value))];
        }
    }
}
