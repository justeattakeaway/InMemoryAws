// Translated from behavioral/s3/check_s3_csv_get_if_unmodified_since_is_evaluated_against_the_addressed_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-if-unmodified-since-is-evaluated-against-the-addressed-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetIfUnmodifiedSinceIsEvaluatedAgainstTheAddressedVersion
{
    /// <summary>
    /// With VersionId, If-Unmodified-Since is compared to that version's own LastModified, not the
    /// latest's: a date between the two writes reads the original and rejects the newer version, and
    /// an unqualified GET follows the latest the same way.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-if-unmodified-since-is-evaluated-against-the-addressed-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-ius-", tags: [("sim2real", "true")]);
        var v1 = (await S3CsvEstate.Seed(s3, bucket)).VersionId;
        var modified1 = await S3Fidelity.LastModified(s3, bucket, S3CsvEstate.Key, v1);
        await S3Fidelity.AfterSecond(ctx, bucket, modified1);
        var newer = S3CsvEstate.CsvWithAmy;
        var v2 = (await S3CsvEstate.Seed(s3, bucket, body: newer)).VersionId;
        var modified2 = await S3Fidelity.LastModified(s3, bucket, S3CsvEstate.Key, v2);
        Ensure(
            v1 != v2 && modified2 > modified1,
            $"two writes must mint two versions with increasing LastModified; got {Py.Repr((v1, modified1.ToString("o"), v2, modified2.ToString("o")))}");
        var between = modified1;

        var old = await S3CsvEstate.ReadVersion(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => { r.VersionId = v1; r.UnmodifiedSinceDate = between; }));
        Ensure(
            Py.Equal(old, (200, v1, S3CsvEstate.Csv)),
            "If-Unmodified-Since=<the original's own LastModified> with its VersionId must read the "
            + $"original (not yet modified since that instant); got {Py.Repr(old)}");
        var err = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => { r.VersionId = v2; r.UnmodifiedSinceDate = between; }));
        Ensure(
            err == Precondition,
            $"the same date while addressing the NEWER version must be {Py.Repr(Precondition)} (that version "
            + $"was written after it); got {Py.Repr(err)}");
        err = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.UnmodifiedSinceDate = between));
        Ensure(
            err == Precondition,
            "an unqualified GET addresses the latest version, so the same date must be "
            + $"{Py.Repr(Precondition)}; got {Py.Repr(err)}");
        var latest = await S3CsvEstate.ReadVersion(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.UnmodifiedSinceDate = modified2 + TimeSpan.FromDays(1)));
        Ensure(
            Py.Equal(latest, (200, v2, newer)),
            $"an unqualified GET with a date after the latest write must read the newer CSV; got {Py.Repr(latest)}");
    }

    private static readonly (string? Code, int Status, string? Message) Precondition =
        ("PreconditionFailed", 412, "At least one of the pre-conditions you specified did not hold");
}
