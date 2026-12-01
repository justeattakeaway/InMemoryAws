// Translated from behavioral/s3/check_s3_csv_get_range_starting_at_the_object_size_rejected_invalid_range.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-range-starting-at-the-object-size-rejected-invalid-range</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetRangeStartingAtTheObjectSizeRejectedInvalidRange
{
    private const string Check = "s3-csv-get-range-starting-at-the-object-size-rejected-invalid-range";

    /// <summary>
    /// A Range starting at the object's size is 416 InvalidRange on both GetObject and HeadObject;
    /// one starting at the last byte is satisfiable on both. The boundary is exact: offset size-1 is
    /// satisfiable, offset size is not.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-range-starting-at-the-object-size-rejected-invalid-range")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-ir-", tags: S3CsvEstate.CheckTag(Check));
        await S3CsvEstate.Seed(s3, bucket);
        var csv = S3CsvEstate.Csv;
        var size = csv.Length;

        using (var resp = await S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.ByteRange = new ByteRange($"bytes={size - 1}-")))
        {
            var ctl = ((int)resp.HttpStatusCode, await S3Fidelity.ReadBody(resp), resp.ContentRange);
            Ensure(
                Py.Equal(ctl, (206, csv[^1..], $"bytes {size - 1}-{size - 1}/{size}")),
                $"positive control: the last byte must be satisfiable; got {Py.Repr(ctl)}");
        }

        var got = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.ByteRange = new ByteRange($"bytes={size}-")));
        Ensure(
            got == ("InvalidRange", 416, "The requested range is not satisfiable"),
            "a GetObject range starting at the size must be 416 InvalidRange with S3's own message; "
            + $"got {Py.Repr(got)}");

        var head = await S3Fidelity.HeadObject(s3, bucket, S3CsvEstate.Key, r => r.Range = $"bytes={size - 1}-");
        Ensure(
            head.ContentLength == 1,
            $"HeadObject must agree the last byte is satisfiable and report ContentLength 1; got {head.ContentLength}");
        var (headCode, headStatus, _) = await S3Fidelity.BotoError(() => S3Fidelity.HeadObject(s3, bucket, S3CsvEstate.Key, r => r.Range = $"bytes={size}-"));
        Ensure(
            (headCode, headStatus) == ("416", 416),
            "HeadObject must agree a range starting at the size is unsatisfiable, reporting the bare "
            + "status 416 as its code since a HEAD refusal carries no body to parse; got "
            + Py.Repr((headCode, headStatus)));
    }
}
