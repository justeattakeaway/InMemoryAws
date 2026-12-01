// Translated from behavioral/s3/check_s3_txtsim_seeded_text_object_metadata_round_trips.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-seeded-text-object-metadata-round-trips</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimSeededTextObjectMetadataRoundTrips
{
    private const string Check = "s3-txtsim-seeded-text-object-metadata-round-trips";

    private static byte[] Body => "sample text file uploaded to S3."u8.ToArray();

    /// <summary>
    /// HeadObject reports the declared content type, exact length, a quoted-MD5 ETag, SSE-S3
    /// DERIVED from the bucket's default encryption though the PUT named none, and a version id;
    /// GetObject agrees on all of it.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-seeded-text-object-metadata-round-trips")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // _make_bucket: versioned, SSE-S3 by default, all public access blocked.
        var name = await S3Fidelity.ScenarioBucket(ctx, "sim2real-txtsim-", [("sim2real-check", Check)], versioned: true, sseAlgorithm: "AES256", blockPublicAccess: true);
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = name, Key = "dev_data.txt", InputStream = new MemoryStream(Body), ContentType = "text/plain" });
#pragma warning disable CA5351 // The S3 ETag contract, not security.
        var md5 = "\"" + Convert.ToHexStringLower(MD5.HashData(Body)) + "\"";
#pragma warning restore CA5351

        var head = await s3.GetObjectMetadataAsync(name, "dev_data.txt");
        var observed = (head.Headers.ContentType, head.ContentLength, head.ETag, head.ServerSideEncryptionMethod?.Value);
        var want = ("text/plain", (long)Body.Length, md5, "AES256");
        Ensure(
            observed == want,
            "HeadObject must report the declared type, the body's length, the quoted MD5 ETag and the "
            + $"bucket-default SSE-S3; it reported {Py.Repr(observed)}");
        Ensure(
            !string.IsNullOrEmpty(head.VersionId) && head.VersionId == put.VersionId,
            $"a versioned bucket must assign a version id and report the same one on HEAD; PUT said {Py.Repr(put.VersionId)}, HEAD said {Py.Repr(head.VersionId)}");

        using var got = await s3.GetObjectAsync(name, "dev_data.txt");
        var body = await S3Fidelity.ReadBody(got);
        var gotTriple = (body, got.ETag, got.ContentLength);
        Ensure(
            body.SequenceEqual(Body) && got.ETag == md5 && got.ContentLength == Body.Length,
            $"GetObject must return the same bytes, ETag and length; it returned {Py.Repr(gotTriple)}");
    }
}
