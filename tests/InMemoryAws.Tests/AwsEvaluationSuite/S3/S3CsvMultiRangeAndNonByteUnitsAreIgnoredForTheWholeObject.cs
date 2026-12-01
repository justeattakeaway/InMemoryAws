// Translated from behavioral/s3/check_s3_csv_multi_range_and_non_byte_units_are_ignored_for_the_whole_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-multi-range-and-non-byte-units-are-ignored-for-the-whole-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvMultiRangeAndNonByteUnitsAreIgnoredForTheWholeObject
{
    private const string Check = "s3-csv-multi-range-and-non-byte-units-are-ignored-for-the-whole-object";

    /// <summary>
    /// A multi-range or a non-bytes-unit Range is ignored, not rejected, by GetObject and HeadObject:
    /// each answers 200 for the whole object with no Content-Range, since S3 supports only one
    /// byte range per request.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-multi-range-and-non-byte-units-are-ignored-for-the-whole-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-mr-", tags: S3CsvEstate.CheckTag(Check));
        await S3CsvEstate.Seed(s3, bucket);
        string[] ranges = ["bytes=0-3,5-8", "lines=1-2"];

        // The .NET SDK signs the Range header as given, but HttpClient then rewrites a multi-range
        // value ("bytes=0-3, 5-8"), breaking the signature; botocore sends it verbatim. So these
        // requests go over raw HTTP, the header kept as written.
        var got = new Dictionary<string, (int, string?, byte[])>();
        foreach (var rng in ranges)
        {
            var resp = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, S3CsvEstate.Key, headers: new Dictionary<string, string> { ["Range"] = rng });
            got[rng] = (resp.Status, resp.Header("content-range"), resp.Body);
        }

        var want = ranges.ToDictionary(rng => rng, _ => (200, (string?)null, S3CsvEstate.Csv));
        Ensure(Py.Equal(got, want), $"an unsupported Range must be ignored; want {Py.Repr(want)}, got {Py.Repr(got)}");

        var gotHead = new Dictionary<string, (int, string?, long)>();
        foreach (var rng in ranges)
        {
            var resp = await S3Fidelity.RawObject(ctx, HttpMethod.Head, bucket, S3CsvEstate.Key, headers: new Dictionary<string, string> { ["Range"] = rng });
            gotHead[rng] = (resp.Status, resp.Header("content-range"), long.Parse(resp.Header("content-length") ?? "-1", System.Globalization.CultureInfo.InvariantCulture));
        }

        var wantHead = ranges.ToDictionary(rng => rng, _ => (200, (string?)null, (long)S3CsvEstate.Csv.Length));
        Ensure(
            Py.Equal(gotHead, wantHead),
            "a HEAD with an unsupported Range must report the whole object, no ContentRange; "
            + $"want {Py.Repr(wantHead)}, got {Py.Repr(gotHead)}");
    }
}
