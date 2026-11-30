// Translated from behavioral/s3/check_s3_csvcols_get_object_returns_a_bom_crlf_utf8_csv_and_its_charset_verbatim.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-get-object-returns-a-bom-crlf-utf8-csv-and-its-charset-verbatim</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsGetObjectReturnsABomCrlfUtf8CsvAndItsCharsetVerbatim
{
    private const string Check = "s3-csvcols-get-object-returns-a-bom-crlf-utf8-csv-and-its-charset-verbatim";

    /// <summary>
    /// A BOM-prefixed, CRLF, multi-byte UTF-8 CSV downloads byte for byte with its charset Content-Type,
    /// a ContentLength and listed Size counted in bytes, and an ETag that is the bytes' MD5.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-get-object-returns-a-bom-crlf-utf8-csv-and-its-charset-verbatim")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.ScenarioBucket(ctx, "sim2real-scn-csvcols-", [("sim2real", Check)], sseAlgorithm: "AES256");
        var seed = SeedBytes;
        Ensure(seed.Length != Encoding.UTF8.GetString(seed).Length, "test setup: the seed must be multi-byte");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = SeedKey, InputStream = new MemoryStream(seed), ContentType = ContentType });

        using var resp = await s3.GetObjectAsync(bucket, SeedKey);
        var body = await S3Fidelity.ReadBody(resp);
        Ensure(
            body.AsSpan().SequenceEqual(seed),
            $"the download must equal the stored bytes, BOM and CRLF included; got {Py.Repr(body[..Math.Min(40, body.Length)])}...");
        var md5 = S3Fidelity.Md5ETag(seed);
        var got = (resp.Headers.ContentType, resp.ContentLength, resp.ETag);
        var want = (ContentType, (long)seed.Length, md5);
        Ensure(
            got == want,
            $"GetObject must report (ContentType, ContentLength in bytes, MD5 ETag) {Py.Repr(want)}; got {Py.Repr(got)}");
        // body.decode("utf-8-sig"): the BOM dropped.
        var header = Encoding.UTF8.GetString(body.AsSpan(3)).Split("\r\n")[0].Split(',');
        Ensure(
            header.SequenceEqual(["product_id", "Désignation", "Größe", "类别"]),
            $"the decoded header must name the four columns; got {Py.Repr(header)}");

        var listed = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = SeedKey })).S3Objects
            .Select(o => (o.Key, o.Size, o.ETag)).ToList();
        Ensure(
            Py.Equal(listed, new List<(string, long, string)> { (SeedKey, seed.Length, md5) }),
            $"the listing must count the same bytes and ETag; got {Py.Repr(listed)}");
    }

    private const string SeedKey = "products-export.csv";
    private const string ContentType = "text/csv; charset=utf-8";

    /// <summary><c>_SEED_BYTES</c>: a UTF-8 BOM, then CRLF-separated rows with multi-byte characters.</summary>
    private static byte[] SeedBytes => [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("product_id,Désignation,Größe,类别\r\nPROD001,Café crème,L,饮料\r\nPROD002,Thé,M,饮料")];
}
