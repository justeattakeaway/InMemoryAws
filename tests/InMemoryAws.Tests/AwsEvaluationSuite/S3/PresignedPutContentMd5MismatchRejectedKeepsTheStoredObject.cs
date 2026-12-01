// Translated from behavioral/s3/check_presigned_put_content_md5_mismatch_rejected_keeps_the_stored_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.presigned-put-content-md5-mismatch-rejected-keeps-the-stored-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class PresignedPutContentMd5MismatchRejectedKeepsTheStoredObject
{
    private const string Key = "uploads/report.csv";
    private const string Type = "text/csv";
    private static readonly byte[] First = "id,amount\n1,40\n2,75\n"u8.ToArray();
    private static readonly byte[] Second = "id,amount\n1,41\n2,76\n"u8.ToArray();

    // Same length as Second, different bytes: only the digest disagrees.
    private static readonly byte[] Tampered = "id,amount\n1,99\n2,99\n"u8.ToArray();

    /// <summary>
    /// A presigned PUT stores its body and answers 200 with the MD5 ETag and SSE header, no body.
    /// A body that fails the URL's signed Content-MD5 is refused 400 BadDigest and leaves the stored
    /// object as it was; the matching body through that same URL then replaces it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/PresignedUrlUploadObject.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.presigned-put-content-md5-mismatch-rejected-keeps-the-stored-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // Virtual-hosted addressing signs for the bucket's regional host, which a new bucket answers
        // at once; the global host redirects until the bucket's name has propagated.
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-");

        // Positive control: the first upload, graded on the raw answer and then by independent reads.
        var (url, headers) = SignedUpload(ctx, bucket, First);
        var (status, answer, body) = await S3Fidelity.Send(ctx, "PUT", url, headers, First);
        Ensure(status == 200, $"presigned PUT returned {status}, expected 200: {S3Fidelity.Head(body, 300)}");
        Ensure(body.Length == 0, $"a successful presigned PUT answered with a body: {S3Fidelity.Head(body, 300)}");
        Ensure(
            answer.GetValueOrDefault("etag") == QuotedHex(First),
            $"presigned PUT ETag header is {Py.Repr(answer.GetValueOrDefault("etag"))}, expected {Py.Repr(QuotedHex(First))}");
        Ensure(
            answer.GetValueOrDefault("x-amz-server-side-encryption") == "AES256",
            "presigned PUT x-amz-server-side-encryption header is " +
            $"{Py.Repr(answer.GetValueOrDefault("x-amz-server-side-encryption"))}, expected 'AES256' (default encryption)");
        Ensure(
            !answer.ContainsKey("x-amz-version-id"),
            $"a PUT into an unversioned bucket answered x-amz-version-id {Py.Repr(answer.GetValueOrDefault("x-amz-version-id"))}");
        await AssertStored(s3, bucket, First, "after the first presigned PUT");

        // Break one thing: the second URL signs the digest of Second, the body sent is Tampered.
        var (url2, headers2) = SignedUpload(ctx, bucket, Second);
        (status, answer, body) = await S3Fidelity.Send(ctx, "PUT", url2, headers2, Tampered);
        Ensure(
            status == 400,
            $"a presigned PUT whose body does not match its signed Content-MD5 returned {status}, " +
            $"expected 400: {S3Fidelity.Head(body, 300)}");
        var got = S3Fidelity.XmlCodeMessage(body);
        Ensure(
            got == ("BadDigest", "The Content-MD5 you specified did not match what we received."),
            $"the digest-mismatched presigned PUT returned error {S3Fidelity.Repr(got)}");
        Ensure(!answer.ContainsKey("etag"), $"the refused presigned PUT still answered an ETag {Py.Repr(answer.GetValueOrDefault("etag"))}");
        await AssertStored(s3, bucket, First, "after the refused presigned PUT");

        // Restore: the identical URL with the body its digest names replaces the stored object.
        (status, answer, body) = await S3Fidelity.Send(ctx, "PUT", url2, headers2, Second);
        Ensure(status == 200, $"the same presigned URL with the matching body returned {status}: {S3Fidelity.Head(body, 300)}");
        Ensure(
            answer.GetValueOrDefault("etag") == QuotedHex(Second),
            $"the replacing PUT's ETag header is {Py.Repr(answer.GetValueOrDefault("etag"))}, " +
            $"expected {Py.Repr(QuotedHex(Second))}");
        await AssertStored(s3, bucket, Second, "after the replacing presigned PUT");
        var keys = ((await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).S3Objects ?? [])
            .Select(o => (o.Key, o.Size))
            .ToList();
        Ensure(
            keys is [var only] && only == (Key, (long?)Second.Length),
            $"the bucket lists [{string.Join(", ", keys.Select(k => $"({Py.Repr(k.Key)}, {k.Size})"))}], expected only {Py.Repr(Key)} at {Second.Length} bytes");
    }

    private static string Md5Base64(byte[] data) => Convert.ToBase64String(MD5.HashData(data));

    /// <summary><c>_quoted_hex(data)</c>: the ETag S3 answers for a single-part SSE-S3 upload: the quoted hex MD5 of the bytes.</summary>
    private static string QuotedHex(byte[] data) => "\"" + Convert.ToHexStringLower(MD5.HashData(data)) + "\"";

    /// <summary>
    /// <c>_signed_upload(signer, bucket, body)</c>: a presigned PUT for <see cref="Key"/> that signs
    /// Content-MD5 of <paramref name="body"/>, and the headers it requires.
    /// </summary>
    private static (string Url, Dictionary<string, string> Headers) SignedUpload(FidelityContext ctx, string bucket, byte[] body)
    {
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = Type,
            ["Content-MD5"] = Md5Base64(body),
            ["x-amz-meta-stage"] = "draft",
        };
        return (S3Fidelity.Presign(ctx, "PUT", bucket, Key, 600, signedHeaders: headers), headers);
    }

    /// <summary><c>_assert_stored(s3, bucket, body, what)</c>.</summary>
    private static async Task AssertStored(IAmazonS3 s3, string bucket, byte[] body, string what)
    {
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = Key });
        Ensure(head.ETag == QuotedHex(body), $"{what}: HeadObject ETag is {Py.Repr(head.ETag)}, expected {Py.Repr(QuotedHex(body))}");
        Ensure(head.ContentLength == body.Length, $"{what}: HeadObject ContentLength is {head.ContentLength}, expected {body.Length}");
        Ensure(head.Headers.ContentType == Type, $"{what}: HeadObject ContentType is {Py.Repr(head.Headers.ContentType)}, expected {Py.Repr(Type)}");
        var metadata = S3Fidelity.UserMetadata(head.Metadata);
        Ensure(
            metadata.Count == 1 && metadata.GetValueOrDefault("stage") == "draft",
            $"{what}: HeadObject Metadata is {Py.Repr(metadata)}, expected {{'stage': 'draft'}}");
        var got = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(got.SequenceEqual(body), $"{what}: GetObject returned {Py.Repr(got)}, expected {Py.Repr(body)}");
    }
}
