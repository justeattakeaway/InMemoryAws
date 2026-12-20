// Translated from behavioral/s3/check_presigned_put_with_a_content_type_other_than_the_signed_one_rejected_and_keeps_the_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.presigned-put-with-a-content-type-other-than-the-signed-one-rejected-and-keeps-the-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class PresignedPutWithAContentTypeOtherThanTheSignedOneRejectedAndKeepsTheVersion
{
    private const string Check = "presigned-put-with-a-content-type-other-than-the-signed-one-rejected-and-keeps-the-version";
    private const string SigMismatch = "The request signature we calculated does not match the signature you provided. Check your key and signing method.";

    /// <summary>
    /// A presigned PUT sent with a Content-Type other than the signed one is refused 403
    /// SignatureDoesNotMatch and adds no version; the signed type stores the body as a new version.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/PresignedUrlUploadObject.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/sigv4-query-string-auth.html
    /// </summary>
    [Test]
    [DisplayName("s3.presigned-put-with-a-content-type-other-than-the-signed-one-rejected-and-keeps-the-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-psct-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);
        const string key = "reports/daily.csv";
        var original = "id,total\n1,10\n"u8.ToArray();
        var first = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(original), ContentType = "text/csv" });
        var firstVersion = first.VersionId;

        // signer.generate_presigned_url("put_object", Params={..., "ContentType": "text/csv"}): the type is a signed header.
        var url = S3Fidelity.Presign(ctx, "PUT", bucket, key, 600, new Dictionary<string, string> { ["content-type"] = "text/csv" });
        var upload = "id,total\n1,10\n2,25\n"u8.ToArray();
        var (status, headers, raw) = await S3Fidelity.Send(ctx, "PUT", url, new Dictionary<string, string> { ["Content-Type"] = "application/json" }, upload);
        Ensure(status == 403, $"PUT with an unsigned Content-Type answered {status}, expected 403");
        Ensure(!headers.ContainsKey("x-amz-version-id"), $"the refused PUT named a version: {Py.Repr(headers.GetValueOrDefault("x-amz-version-id"))}");
        var got = S3Fidelity.XmlCodeMessage(raw);
        Ensure(got == ("SignatureDoesNotMatch", SigMismatch), $"refusal was {S3Fidelity.Repr(got)}");
        var afterRefusal = await Versions(s3, bucket, key);
        Ensure(afterRefusal.SequenceEqual([firstVersion]), $"after the refused PUT the key holds {afterRefusal.Count} version(s), expected only the first");
        using (var still = await s3.GetObjectAsync(bucket, key))
        {
            Ensure((await S3Fidelity.ReadBody(still)).AsSpan().SequenceEqual(original), "the refused PUT changed the current object's body");
            Ensure(still.Headers.ContentType == "text/csv", $"current Content-Type is {Py.Repr(still.Headers.ContentType)}");
        }

        (status, headers, raw) = await S3Fidelity.Send(ctx, "PUT", url, new Dictionary<string, string> { ["Content-Type"] = "text/csv" }, upload);
        Ensure(status == 200, $"PUT with the signed Content-Type answered {status}: {Py.Repr(raw.Take(300).ToArray())}");
        Ensure(raw.Length == 0, $"the accepted PUT carried a body: {Py.Repr(raw.Take(200).ToArray())}");
        var wantEtag = $"\"{Convert.ToHexStringLower(MD5.HashData(upload))}\"";
        Ensure(headers.GetValueOrDefault("etag") == wantEtag, $"ETag header was {Py.Repr(headers.GetValueOrDefault("etag"))}, expected the body's MD5 {Py.Repr(wantEtag)}");
        var newVersion = headers.GetValueOrDefault("x-amz-version-id");
        Ensure(!string.IsNullOrEmpty(newVersion) && newVersion != firstVersion, $"the accepted PUT named version {Py.Repr(newVersion)}; expected a new version id");
        Ensure(
            (await Versions(s3, bucket, key)).SequenceEqual(new[] { firstVersion, newVersion! }.Order(StringComparer.Ordinal)),
            "the key should hold exactly the first version and the one the presigned PUT named");
        using (var current = await s3.GetObjectAsync(bucket, key))
        {
            var stored = await S3Fidelity.ReadBody(current);
            Ensure(stored.AsSpan().SequenceEqual(upload), $"current body is {Py.Repr(stored)}, expected the presigned upload");
            Ensure(current.VersionId == newVersion, "the current version is not the one the PUT named");
            Ensure(current.Headers.ContentType == "text/csv", $"stored Content-Type {Py.Repr(current.Headers.ContentType)}");
        }

        using var old = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = firstVersion });
        var oldBody = await S3Fidelity.ReadBody(old);
        Ensure(oldBody.AsSpan().SequenceEqual(original), $"the first version's body became {Py.Repr(oldBody)}");
    }

    /// <summary><c>_versions</c>: the key's version ids, sorted.</summary>
    private static async Task<List<string>> Versions(IAmazonS3 s3, string bucket, string key) =>
        [.. ((await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = key })).Versions ?? [])
            .Where(v => v.Key == key && v.IsDeleteMarker != true)
            .Select(v => v.VersionId)
            .Order(StringComparer.Ordinal)];
}
