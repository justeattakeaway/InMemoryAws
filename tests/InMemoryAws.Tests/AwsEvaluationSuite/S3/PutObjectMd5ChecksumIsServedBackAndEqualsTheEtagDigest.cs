// Translated from behavioral/s3/check_put_object_md5_checksum_is_served_back_and_equals_the_etag_digest.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-md5-checksum-is-served-back-and-equals-the-etag-digest</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectMd5ChecksumIsServedBackAndEqualsTheEtagDigest
{
    private static readonly byte[] Ledger = Encoding.UTF8.GetBytes(string.Concat(
        Enumerable.Range(0, 160).Select(i => string.Create(CultureInfo.InvariantCulture, $"entry {i:0000}: credit {i * 7 % 300} units\n"))));

    private static readonly byte[] Rewrite = "replacement ledger, single line\n"u8.ToArray();

    /// <summary>
    /// An object written with an x-amz-checksum-md5 digest keeps it as its FULL_OBJECT MD5 checksum
    /// on HEAD, GET, GetObjectAttributes and listing, its bytes hash to the ETag, and an overwrite
    /// without that digest drops it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-md5-checksum-is-served-back-and-equals-the-etag-digest")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-md5echo-");
        const string key = "books/ledger.txt";
        var want = Convert.ToBase64String(S3Fidelity.Md5(Ledger));

        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Ledger), ChecksumMD5 = want });
        Ensure(put.ChecksumMD5 == want, $"PutObject answered ChecksumMD5 {Py.Repr(put.ChecksumMD5)}, expected {Py.Repr(want)}");

        var head = await Head(s3, bucket, key);
        Ensure(
            (head.ChecksumMD5, head.ChecksumType?.Value) == (want, "FULL_OBJECT"),
            $"HeadObject reported ChecksumMD5 {Py.Repr(head.ChecksumMD5)} with ChecksumType {Py.Repr(head.ChecksumType?.Value)}, expected {Py.Repr(want)} and 'FULL_OBJECT'");
        var etagHex = head.ETag.Trim('"');
        var decoded = Convert.ToHexStringLower(Convert.FromBase64String(head.ChecksumMD5));
        Ensure(decoded == etagHex, $"the stored MD5 checksum decodes to {Py.Repr(decoded)}, but the single-part ETag is {Py.Repr(etagHex)}");

        using (var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED }))
        {
            var body = await S3Fidelity.ReadBody(got);
            Ensure(body.AsSpan().SequenceEqual(Ledger), $"GetObject returned {body.Length} bytes that differ from the {Ledger.Length} written");
            Ensure(got.ChecksumMD5 == want, $"GetObject with ChecksumMode ENABLED reported ChecksumMD5 {Py.Repr(got.ChecksumMD5)}, expected {Py.Repr(want)}");
        }

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = key,
            ObjectAttributes = [ObjectAttributes.Checksum, ObjectAttributes.ETag, ObjectAttributes.ObjectSize],
        });
        Ensure(attrs.Checksum?.ChecksumMD5 == want, $"GetObjectAttributes Checksum is {Py.Repr(S3Fidelity.AllChecksumMembers(attrs.Checksum))}, expected ChecksumMD5 {Py.Repr(want)}");
        Ensure(
            (attrs.ETag?.Trim('"'), attrs.ObjectSize) == (S3Fidelity.Md5Hex(Ledger), Ledger.Length),
            $"GetObjectAttributes reported ETag {Py.Repr(attrs.ETag)} and size {Py.Repr(attrs.ObjectSize)}");

        var listed = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = key })).S3Objects ?? [];
        var rows = listed.Select(S3Fidelity.ListedChecksum).ToList();
        Ensure(
            rows is [var row] && row.Key == key && row.Algorithms is ["MD5"] && row.Type == "FULL_OBJECT",
            $"ListObjectsV2 described the object as {Py.Repr(rows)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Rewrite), ChecksumAlgorithm = ChecksumAlgorithm.SHA256 });
        var after = await Head(s3, bucket, key);
        var sha = S3Fidelity.Sha256B64(Rewrite);
        Ensure(
            (after.ChecksumMD5, after.ChecksumSHA256) == (null, sha),
            $"after an overwrite with SHA256 the object reports ChecksumMD5 {Py.Repr(after.ChecksumMD5)} "
            + $"and ChecksumSHA256 {Py.Repr(after.ChecksumSHA256)}, expected no MD5 and {Py.Repr(sha)}");
    }

    private static Task<GetObjectMetadataResponse> Head(IAmazonS3 s3, string bucket, string key) =>
        s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
}
