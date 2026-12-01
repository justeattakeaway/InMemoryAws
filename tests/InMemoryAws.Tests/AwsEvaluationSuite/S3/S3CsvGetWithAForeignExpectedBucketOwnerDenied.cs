// Translated from behavioral/s3/check_s3_csv_get_with_a_foreign_expected_bucket_owner_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-with-a-foreign-expected-bucket-owner-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetWithAForeignExpectedBucketOwnerDenied
{
    private const string Check = "s3-csv-get-with-a-foreign-expected-bucket-owner-denied";

    /// <summary>
    /// A version-pinned GetObject still enforces ExpectedBucketOwner on a superseded version.
    ///
    /// A foreign owner is 403 AccessDenied even when the call names an exact, no-longer-current
    /// VersionId, so the guard cannot be bypassed by pinning to history instead of reading live.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-with-a-foreign-expected-bucket-owner-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-ebo-", tags: S3CsvEstate.CheckTag(Check));
        var oldVid = (await S3CsvEstate.Seed(s3, bucket)).VersionId;
        await S3CsvEstate.Seed(s3, bucket, body: CsvV2);
        var mine = ctx.Account;
        const string foreign = "111122223333";

        var ctl = await S3CsvEstate.Read(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => { r.VersionId = oldVid; r.ExpectedBucketOwner = mine; }));
        Ensure(
            Py.Equal(ctl, (200, S3CsvEstate.Csv)),
            $"positive control: the owner's own id must read the superseded version; got {Py.Repr(ctl)}");
        var got = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => { r.VersionId = oldVid; r.ExpectedBucketOwner = foreign; }));
        Ensure(
            got == ("AccessDenied", 403, MismatchMessage),
            "a foreign ExpectedBucketOwner on a version-pinned read must be 403 AccessDenied "
            + $"{Py.Repr(MismatchMessage)}; got {Py.Repr(got)}");
    }

    private const string MismatchMessage = "Access Denied";

    /// <summary><c>_CSV_V2</c>.</summary>
    private static byte[] CsvV2 => "Name,Age,City\nJohn,26,New York\nJane,31,London\nBob,36,Paris"u8.ToArray();
}
