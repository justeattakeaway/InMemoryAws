// Translated from behavioral/s3/check_s3_csv_get_part_number_past_a_single_part_object_rejected_invalid_part_number.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-part-number-past-a-single-part-object-rejected-invalid-part-number</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetPartNumberPastASinglePartObjectRejectedInvalidPartNumber
{
    /// <summary>
    /// GetObject PartNumber=2 on a single-part object is 416 InvalidPartNumber with that exact
    /// message; HeadObject carries no error body, so the identical rejection surfaces only as a bare
    /// 416. PartNumber=1 on either verb serves the whole object, never a PartsCount.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-part-number-past-a-single-part-object-rejected-invalid-part-number")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-pn-");
        await S3CsvEstate.Seed(s3, bucket);
        var csv = S3CsvEstate.Csv;

        using (var got1 = await S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.PartNumber = 1))
        {
            var ctl = ((int)got1.HttpStatusCode, await S3Fidelity.ReadBody(got1), got1.ContentRange, got1.PartsCount);
            Ensure(
                Py.Equal(ctl, (206, csv, $"bytes 0-{csv.Length - 1}/{csv.Length}", (int?)null)),
                $"positive control: part 1 of a single-part object is the whole object as 206 with no PartsCount; got {Py.Repr(ctl)}");
        }

        var head1 = await S3Fidelity.HeadObject(s3, bucket, S3CsvEstate.Key, r => r.PartNumber = 1);
        Ensure(
            (head1.ContentLength, head1.PartsCount) == (csv.Length, null),
            $"HEAD PartNumber=1 on a single-part object must report the whole length {csv.Length} and "
            + $"no PartsCount; got {Py.Repr(head1.ContentLength)}/{Py.Repr(head1.PartsCount)}");

        var (code, status, message) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.PartNumber = 2));
        Ensure(
            (code, status) == ("InvalidPartNumber", 416),
            $"GetObject part 2 of a single-part object must be 416 InvalidPartNumber; got {Py.Repr(code)}/{Py.Repr(status)}");
        Ensure(message == "The requested partnumber is not satisfiable", $"GetObject InvalidPartNumber message mismatch: {Py.Repr(message)}");

        // HeadObject never carries a response body, so the same server-side rejection cannot surface
        // S3's own code or message: botocore falls back to the bare HTTP status and its generic
        // reason phrase instead of "InvalidPartNumber" / "The requested partnumber is not satisfiable".
        var head = await S3Fidelity.BotoError(() => S3Fidelity.HeadObject(s3, bucket, S3CsvEstate.Key, r => r.PartNumber = 2));
        Ensure(
            head == ("416", 416, "Range Not Satisfiable"),
            "HeadObject part 2 of a single-part object is bodyless, so botocore reports the generic "
            + "HTTP reason instead of S3's own error; expected ('416', 416, 'Range Not Satisfiable'), "
            + $"got {Py.Repr(head)}");

        // Effect absent: the rejected PartNumber=2 reads left part 1 readable at the same bytes.
        var again = await S3CsvEstate.Read(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.PartNumber = 1));
        Ensure(Py.Equal(again, (206, csv)), $"part 1 must still read correctly after the rejected PartNumber=2 calls; got {Py.Repr(again)}");
    }
}
