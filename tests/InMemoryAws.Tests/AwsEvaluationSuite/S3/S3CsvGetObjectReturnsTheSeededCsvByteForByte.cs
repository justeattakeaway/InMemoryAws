// Translated from behavioral/s3/check_s3_csv_get_object_returns_the_seeded_csv_byte_for_byte.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text;
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-object-returns-the-seeded-csv-byte-for-byte</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetObjectReturnsTheSeededCsvByteForByte
{
    private const string Check = "s3-csv-get-object-returns-the-seeded-csv-byte-for-byte";

    /// <summary>
    /// GetObject on the seeded CSV returns its 58 bytes exactly, and they parse to the header and
    /// three rows, with the stored Content-Type and the bucket's SSE-KMS marker carried on the read.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-object-returns-the-seeded-csv-byte-for-byte")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-get-", tags: S3CsvEstate.CheckTag(Check));
        await S3CsvEstate.Seed(s3, bucket);
        using var resp = await s3.GetObjectAsync(bucket, S3CsvEstate.Key);
        var (status, body) = ((int)resp.HttpStatusCode, await S3Fidelity.ReadBody(resp));
        Ensure(status == 200, $"a plain GetObject must answer 200; got {status}");
        Ensure(
            resp.ContentLength == S3CsvEstate.Csv.Length && S3CsvEstate.Csv.Length == 58,
            $"ContentLength must be the 58 bytes stored; got {resp.ContentLength}");
        Ensure(body.AsSpan().SequenceEqual(S3CsvEstate.Csv), $"the body must be the seeded bytes exactly; got {Py.Repr(body)}");
        // csv.reader(io.StringIO(body.decode("utf-8"))): the seed has no quoting, so a split is the same parse.
        var rows = Encoding.UTF8.GetString(body).Split('\n').Select(line => line.Split(',')).ToList();
        Ensure(rows[0].SequenceEqual(["Name", "Age", "City"]), $"the first row must be the header; got {Py.Repr(rows[..1])}");
        Ensure(
            rows[1..].Select(r => r[0]).SequenceEqual(["John", "Jane", "Bob"]),
            $"three data rows in seeded order must follow the header; got {Py.Repr(rows[1..])}");
        var ages = rows[1..].ToDictionary(r => r[0], r => int.Parse(r[1], CultureInfo.InvariantCulture));
        Ensure(
            Py.Equal(ages, new Dictionary<string, int> { ["John"] = 25, ["Jane"] = 30, ["Bob"] = 35 }),
            $"each row must keep its Age column; got {Py.Repr(rows[1..])}");
        var got = (resp.Headers.ContentType, resp.ServerSideEncryptionMethod?.Value);
        Ensure(
            got == ("text/csv", "aws:kms"),
            "the read must carry the stored Content-Type and the bucket's SSE-KMS default; got "
            + $"{Py.Repr(got.Item1)}, {Py.Repr(got.Item2)}");
    }
}
