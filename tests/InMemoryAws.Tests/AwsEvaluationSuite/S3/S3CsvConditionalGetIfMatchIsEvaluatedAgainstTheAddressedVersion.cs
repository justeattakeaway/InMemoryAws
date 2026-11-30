// Translated from behavioral/s3/check_s3_csv_conditional_get_if_match_is_evaluated_against_the_addressed_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-conditional-get-if-match-is-evaluated-against-the-addressed-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvConditionalGetIfMatchIsEvaluatedAgainstTheAddressedVersion
{
    /// <summary>
    /// With VersionId, If-Match is compared to that version's ETag, not the latest's: the original
    /// CSV's ETag reads the original and the newer ETag on it is 412, and the reverse holds unqualified.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-conditional-get-if-match-is-evaluated-against-the-addressed-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-cnd-", tags: [("sim2real", "true")]);
        var newer = S3CsvEstate.CsvWithAmy;
        var first = await S3CsvEstate.Seed(s3, bucket);
        var second = await S3CsvEstate.Seed(s3, bucket, body: newer);
        var (v1, etag1, v2, etag2) = (first.VersionId, first.ETag, second.VersionId, second.ETag);
        Ensure(
            v1 != v2 && etag1 != etag2,
            $"two different bodies must mint two versions with two ETags; got {Py.Repr((v1, etag1, v2, etag2))}");

        var old = await S3CsvEstate.ReadVersion(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => { r.VersionId = v1; r.EtagToMatch = etag1; }));
        Ensure(
            Py.Equal(old, (200, v1, S3CsvEstate.Csv)),
            $"If-Match on the original's own ETag with its VersionId must read the original; got {Py.Repr(old)}");
        var err = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => { r.VersionId = v1; r.EtagToMatch = etag2; }));
        Ensure(
            err == Precondition,
            $"If-Match on the LATEST ETag while addressing the original must be {Py.Repr(Precondition)}; got {Py.Repr(err)}");

        err = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.EtagToMatch = etag1));
        Ensure(
            err == Precondition,
            "an unqualified GET addresses the latest version, so the original's ETag must be "
            + $"{Py.Repr(Precondition)}; got {Py.Repr(err)}");
        var latest = await S3CsvEstate.ReadVersion(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.EtagToMatch = etag2));
        Ensure(
            Py.Equal(latest, (200, v2, newer)),
            $"an unqualified GET with the latest ETag must read the newer CSV; got {Py.Repr(latest)}");
    }

    private static readonly (string? Code, int Status, string? Message) Precondition =
        ("PreconditionFailed", 412, "At least one of the pre-conditions you specified did not hold");
}
