// Translated from behavioral/s3/check_s3_csv_get_object_range_on_a_noncurrent_version_reads_the_old_bytes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-object-range-on-a-noncurrent-version-reads-the-old-bytes</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetObjectRangeOnANoncurrentVersionReadsTheOldBytes
{
    /// <summary>
    /// A suffix or open-ended Range with VersionId clamps to THAT version's own last byte, not
    /// the longer overwrite's, and the body and VersionId returned are the original's, not the latest's.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-object-range-on-a-noncurrent-version-reads-the-old-bytes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-rng-", tags: [("sim2real", "true")]);
        var csv = S3CsvEstate.Csv;
        var newer = Newer;
        var v1 = (await S3CsvEstate.Seed(s3, bucket)).VersionId;
        var v2 = (await S3CsvEstate.Seed(s3, bucket, body: newer)).VersionId;
        Ensure(newer.Length > csv.Length + 10, "test setup: the overwrite must be longer than the original");
        var (oldSize, newSize) = (csv.Length, newer.Length);

        var suffixOld = await Slice(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => { r.VersionId = v1; r.ByteRange = new ByteRange("bytes=-10"); }));
        object want = (206, v1, csv[^10..], $"bytes {oldSize - 10}-{oldSize - 1}/{oldSize}", 10L);
        Ensure(
            Py.Equal(suffixOld, want),
            "a suffix Range on the OLD version must clamp to ITS OWN last byte, not the longer "
            + $"latest version's; want (status, VersionId, body, ContentRange, ContentLength) {Py.Repr(want)}, "
            + $"got {Py.Repr(suffixOld)}");

        var openStart = oldSize - 5;
        var openOld = await Slice(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => { r.VersionId = v1; r.ByteRange = new ByteRange($"bytes={openStart}-"); }));
        want = (206, v1, csv[openStart..], $"bytes {openStart}-{oldSize - 1}/{oldSize}", (long)(oldSize - openStart));
        Ensure(
            Py.Equal(openOld, want),
            "an open-ended Range on the OLD version must clamp to ITS OWN end, not the latest's; "
            + $"want {Py.Repr(want)}, got {Py.Repr(openOld)}");

        var suffixLatest = await Slice(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.ByteRange = new ByteRange("bytes=-10")));
        want = (206, v2, newer[^10..], $"bytes {newSize - 10}-{newSize - 1}/{newSize}", 10L);
        Ensure(
            Py.Equal(suffixLatest, want),
            "the same suffix Range, unqualified, must clamp to the LATEST, longer version's end "
            + $"instead; want {Py.Repr(want)}, got {Py.Repr(suffixLatest)}");
    }

    /// <summary><c>_NEWER</c>.</summary>
    private static byte[] Newer => "Name,Age,Country,Email\nJohn,25,US,john@example.com\nJane,30,UK,jane@example.com"u8.ToArray();

    /// <summary><c>_slice(resp)</c>: (status, VersionId, body, ContentRange, ContentLength) of a ranged GetObject.</summary>
    private static async Task<(int, string?, byte[], string?, long)> Slice(Task<GetObjectResponse> call)
    {
        using var resp = await call;
        return ((int)resp.HttpStatusCode, resp.VersionId, await S3Fidelity.ReadBody(resp), resp.ContentRange, resp.ContentLength);
    }
}
