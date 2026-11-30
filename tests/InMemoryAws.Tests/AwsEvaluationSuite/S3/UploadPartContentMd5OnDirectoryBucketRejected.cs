// Translated from behavioral/s3/check_upload_part_content_md5_on_directory_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-content-md5-on-directory-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartContentMd5OnDirectoryBucketRejected
{
    private const string Check = "upload-part-content-md5-on-directory-bucket-rejected";

    private const string Key = "parts/md5-probe.bin";

    private static readonly byte[] Part = System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("integrity-checked part body\n", 40)));

    /// <summary>
    /// A directory bucket refuses an UploadPart carrying Content-MD5 and stores no part, while the
    /// same correct digest is accepted by a general-purpose bucket and the part without it is stored.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-content-md5-on-directory-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var digest = Convert.ToBase64String(MD5.HashData(Part));

        var general = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-gpmd5");
        var generalUpload = await OpenUpload(ctx, s3, general);
        var gpEtag = (await s3.UploadPartAsync(Request(general, generalUpload, digest))).ETag;
        var wantEtag = $"\"{Convert.ToHexStringLower(MD5.HashData(Part))}\"";
        Ensure(gpEtag == wantEtag, $"a general-purpose UploadPart returned ETag {Py.Repr(gpEtag)}, want the quoted MD5 {Py.Repr(wantEtag)}");
        var gpParts = await PartNumbers(s3, general, generalUpload);
        Ensure(gpParts.SequenceEqual([1]), $"a general-purpose bucket listed parts {Py.Repr(gpParts)} after an UploadPart with a correct Content-MD5, want [1]");

        var directory = await S3Fidelity.DirectoryBucket(ctx, ctx.S3Control, "sim2real-dbmd5");
        var uploadId = await OpenUpload(ctx, s3, directory);
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.UploadPartAsync(Request(directory, uploadId, digest)),
            "the directory bucket accepted Content-MD5 on UploadPart");
        Ensure(
            (code, message) == ("NotImplemented", "This bucket does not support Content Md5 header."),
            $"UploadPart with Content-MD5 raised {S3Fidelity.Repr((code, message))}, want NotImplemented and its message");
        var refusedParts = await PartNumbers(s3, directory, uploadId);
        Ensure(refusedParts.Count == 0, $"the refused UploadPart left parts {Py.Repr(refusedParts)} behind");

        await s3.UploadPartAsync(Request(directory, uploadId, null));
        var listing = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = directory, Key = Key, UploadId = uploadId })).Parts ?? [];
        var stored = listing.Select(p => (p.PartNumber, p.Size)).ToList();
        Ensure(
            stored.SequenceEqual([((int?)1, (long?)Part.Length)]),
            $"the same part without Content-MD5 listed as [{string.Join(", ", stored.Select(s => $"({s.PartNumber}, {s.Size})"))}], want [(1, {Part.Length})]");
    }

    private static UploadPartRequest Request(string bucket, string uploadId, string? md5) => new()
    {
        BucketName = bucket,
        Key = Key,
        UploadId = uploadId,
        PartNumber = 1,
        InputStream = new MemoryStream(Part),
        MD5Digest = md5,
    };

    private static async Task<string> OpenUpload(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, Key)).UploadId;
        Ensure(!string.IsNullOrEmpty(uploadId), $"CreateMultipartUpload on {Py.Repr(bucket)} returned UploadId {Py.Repr(uploadId)}, want a non-empty string");
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, Key, uploadId));
        return uploadId;
    }

    private static async Task<List<int?>> PartNumbers(IAmazonS3 s3, string bucket, string uploadId) =>
        [.. ((await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId })).Parts ?? []).Select(p => p.PartNumber)];
}
