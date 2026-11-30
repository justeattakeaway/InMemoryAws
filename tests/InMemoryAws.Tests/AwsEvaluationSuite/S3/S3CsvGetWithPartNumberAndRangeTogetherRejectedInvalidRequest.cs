// Translated from behavioral/s3/check_s3_csv_get_with_part_number_and_range_together_rejected_invalid_request.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-with-part-number-and-range-together-rejected-invalid-request</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetWithPartNumberAndRangeTogetherRejectedInvalidRequest
{
    /// <summary>
    /// GetObject naming both PartNumber and Range is 400 InvalidRequest with an exact message;
    /// HeadObject rejects the identical combination but its bodyless response surfaces the bare
    /// status string as the code instead, so a HEAD-only client must branch on HTTP status.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-with-part-number-and-range-together-rejected-invalid-request")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-pnr-");
        await S3CsvEstate.Seed(s3, bucket);
        var alone = (
            (await S3CsvEstate.Read(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.PartNumber = 1))).Status,
            (await S3CsvEstate.Read(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.ByteRange = new ByteRange("bytes=0-3")))).Status);
        Ensure(alone == (206, 206), $"positive control: each selector alone must read 206; got {Py.Repr(alone)}");
        var got = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r =>
        {
            r.PartNumber = 1;
            r.ByteRange = new ByteRange("bytes=0-3");
        }));
        Ensure(
            got == ("InvalidRequest", 400, "Cannot specify both Range header and partNumber query parameter"),
            $"PartNumber with Range on GetObject must be 400 InvalidRequest with that exact message; got {Py.Repr(got)}");

        var headAlone = (await S3Fidelity.HeadObject(s3, bucket, S3CsvEstate.Key, r => r.PartNumber = 1)).ContentLength;
        Ensure(headAlone == S3CsvEstate.Csv.Length, $"positive control: HEAD part 1 alone must report the full length; got {Py.Repr(headAlone)}");
        var (headCode, headStatus, _) = await S3Fidelity.BotoError(() => S3Fidelity.HeadObject(s3, bucket, S3CsvEstate.Key, r =>
        {
            r.PartNumber = 1;
            r.Range = "bytes=0-3";
        }));
        Ensure(headStatus == 400, $"PartNumber with Range on HeadObject must also answer 400; got {Py.Repr(headStatus)}");
        Ensure(
            headCode == "400",
            "HEAD carries no XML error body, so botocore has no InvalidRequest code to recover and "
            + $"falls back to the bare status string GetObject's semantic code replaces; got {Py.Repr(headCode)}");
    }
}
