// Translated from behavioral/s3/check_s3_csv_range_starting_at_a_noncurrent_versions_size_rejected_though_satisfiable_on_the_current_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-range-starting-at-a-noncurrent-versions-size-rejected-though-satisfiable-on-the-current-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvRangeStartingAtANoncurrentVersionsSizeRejectedThoughSatisfiableOnTheCurrentObject
{
    /// <summary>
    /// A Range is evaluated against the addressed VersionId's own size, not the current object's:
    /// one starting at its size is 416 InvalidRange on GetObject and HeadObject, even though the
    /// identical range IS satisfiable against the current, longer object.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-range-starting-at-a-noncurrent-versions-size-rejected-though-satisfiable-on-the-current-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-sfx-", tags: [("project", "sim2real"), ("scope", "test")]);
        var csv = S3CsvEstate.Csv;
        var newer = Newer;
        var v1 = (await S3CsvEstate.Seed(s3, bucket)).VersionId;
        await S3CsvEstate.Seed(s3, bucket, body: newer);
        var (oldSize, newSize) = (csv.Length, newer.Length);
        Ensure(oldSize < newSize - 10, "test setup: the overwrite must be longer than the original");

        var control = await Ranged(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => { r.VersionId = v1; r.ByteRange = new ByteRange($"bytes={oldSize - 1}-"); }));
        Ensure(
            Py.Equal(control, (206, csv[^1..], $"bytes {oldSize - 1}-{oldSize - 1}/{oldSize}")),
            $"positive control: the noncurrent version's own last byte must be satisfiable; got {Py.Repr(control)}");

        var got = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => { r.VersionId = v1; r.ByteRange = new ByteRange($"bytes={oldSize}-"); }));
        Ensure(
            got == ("InvalidRange", 416, "The requested range is not satisfiable"),
            "a range starting at the ADDRESSED version's own size must be 416 InvalidRange with S3's "
            + $"own message, scoped to that version's size; got {Py.Repr(got)}");

        var latest = await Ranged(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.ByteRange = new ByteRange($"bytes={oldSize}-")));
        Ensure(
            Py.Equal(latest, (206, newer[oldSize..], $"bytes {oldSize}-{newSize - 1}/{newSize}")),
            "the IDENTICAL range against the current, longer object must be satisfiable, proving the "
            + "earlier 416 was scoped to the noncurrent version's own size and not a blanket refusal; "
            + $"got {Py.Repr(latest)}");

        var (headCode, headStatus, _) = await S3Fidelity.BotoError(() => S3Fidelity.HeadObject(s3, bucket, S3CsvEstate.Key, r => { r.VersionId = v1; r.Range = $"bytes={oldSize}-"; }));
        Ensure(
            (headCode, headStatus) == ("416", 416),
            "HeadObject must agree the same range is unsatisfiable against that version, reporting "
            + $"the bare status 416 since a HEAD refusal carries no body to parse; got {Py.Repr((headCode, headStatus))}");
    }

    /// <summary><c>_NEWER</c>.</summary>
    private static byte[] Newer => "Name,Age,Country,Email\nJohn,25,US,john@example.com\nJane,30,UK,jane@example.com"u8.ToArray();

    /// <summary><c>(*_read(resp), resp.get("ContentRange"))</c>: (status, body, ContentRange).</summary>
    private static async Task<(int, byte[], string?)> Ranged(Task<GetObjectResponse> call)
    {
        using var resp = await call;
        return ((int)resp.HttpStatusCode, await S3Fidelity.ReadBody(resp), resp.ContentRange);
    }
}
