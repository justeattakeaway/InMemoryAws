// Translated from behavioral/s3/check_s3_csvcols_get_object_part_number_beyond_single_part_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-get-object-part-number-beyond-single-part-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsGetObjectPartNumberBeyondSinglePartRejected
{
    /// <summary>
    /// PartNumber=2 on a single-part object is InvalidPartNumber on GetObject; HeadObject rejects the
    /// identical request but its bodyless response surfaces the bare status string as the code instead,
    /// so a HEAD-only client must branch on the HTTP status rather than on GetObject's semantic code.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-get-object-part-number-beyond-single-part-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await Carve(ctx, tags: []);
        var (body, meta) = await GetBytes(s3, bucket, SeedKey, r => r.PartNumber = 1);
        Ensure(body.AsSpan().SequenceEqual(SeedBytes), $"positive control: part 1 of a single-part object is the whole body; got {Py.Repr(body.Take(80).ToArray())}");
        Ensure(
            meta.ContentRange == $"bytes 0-{SeedBytes.Length - 1}/{SeedBytes.Length}",
            $"part 1 must report the full Content-Range; got {Py.Repr(meta.ContentRange)}");
        var (code, _, _) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, SeedKey, r => r.PartNumber = 2));
        Ensure(code == "InvalidPartNumber", $"part 2 of a single-part object must be InvalidPartNumber; got {Py.Repr(code)}");

        var head1 = await S3Fidelity.HeadObject(s3, bucket, SeedKey, r => r.PartNumber = 1);
        Ensure(
            head1.ContentLength == SeedBytes.Length,
            $"HEAD part 1 of a single-part object must report the full length {SeedBytes.Length}; got {head1.ContentLength}");
        var (headCode, headStatus, _) = await S3Fidelity.BotoError(() => S3Fidelity.HeadObject(s3, bucket, SeedKey, r => r.PartNumber = 2));
        Ensure(headStatus == 416, $"HEAD part 2 of a single-part object must answer 416; got {Py.Repr(headStatus)}");
        Ensure(
            headCode == "416",
            "HEAD carries no XML error body, so botocore has no InvalidPartNumber code to recover and "
            + $"falls back to the bare status string GetObject's semantic code replaces; got {Py.Repr(headCode)}");
    }
}
