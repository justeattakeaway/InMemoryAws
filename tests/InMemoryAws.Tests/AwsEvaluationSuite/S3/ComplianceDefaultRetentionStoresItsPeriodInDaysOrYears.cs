// Translated from behavioral/s3/check_compliance_default_retention_stores_its_period_in_days_or_years.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.compliance-default-retention-stores-its-period-in-days-or-years</summary>
[Category("AwsEvaluationSuite")]
public sealed class ComplianceDefaultRetentionStoresItsPeriodInDaysOrYears
{
    private const string Check = "compliance-default-retention-stores-its-period-in-days-or-years";

    /// <summary>
    /// A COMPLIANCE default retention is stored with a Days period, then replaced by a Years one;
    /// a rule naming both periods is refused and leaves the stored rule as it was. No object is written.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-lock-configure.html
    /// </summary>
    [Test]
    [DisplayName("s3.compliance-default-retention-stores-its-period-in-days-or-years")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.TaggedObjectLockBucket(ctx, "sim2real-cdret-", Check);

        await S3Fidelity.PutDefaultRetention(s3, bucket, "COMPLIANCE", days: 1);
        var stored = (await s3.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = bucket })).ObjectLockConfiguration;
        Ensure(stored.ObjectLockEnabled?.Value == "Enabled", $"ObjectLockEnabled read back as {Py.Repr(stored.ObjectLockEnabled?.Value)}, expected 'Enabled'");
        var retention = await S3Fidelity.DefaultRetentionDict(s3, bucket);
        Ensure(Py.Equal(retention, new Dictionary<string, object?> { ["Mode"] = "COMPLIANCE", ["Days"] = 1 }),
            $"the default retention read back as {Rule(retention)}, expected {{'DefaultRetention': {{'Mode': 'COMPLIANCE', 'Days': 1}}}}");

        await S3Fidelity.PutDefaultRetention(s3, bucket, "COMPLIANCE", years: 1);
        var swapped = await S3Fidelity.DefaultRetentionDict(s3, bucket);
        Ensure(Py.Equal(swapped, new Dictionary<string, object?> { ["Mode"] = "COMPLIANCE", ["Years"] = 1 }),
            $"after replacing the period the rule read back as {Rule(swapped)}, expected {{'DefaultRetention': {{'Mode': 'COMPLIANCE', 'Years': 1}}}} with no Days");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutDefaultRetention(s3, bucket, "COMPLIANCE", days: 1, years: 1), "the request was accepted");
        Ensure(got == ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"a default retention naming both Days and Years answered {S3Fidelity.Repr(got)}");
        var after = await S3Fidelity.DefaultRetentionDict(s3, bucket);
        Ensure(Py.Equal(after, new Dictionary<string, object?> { ["Mode"] = "COMPLIANCE", ["Years"] = 1 }),
            $"the refused request changed the stored rule to {Rule(after)}");

        var listed = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket });
        var leaked = (listed.Versions ?? []).Select(v => v.Key).ToList();
        Ensure(leaked.Count == 0, $"the bucket holds versions nothing wrote: {Py.Repr(leaked)}");
    }

    /// <summary><c>stored.get("Rule")</c> as Python's <c>repr</c> shows it.</summary>
    private static string Rule(Dictionary<string, object?>? retention) =>
        retention is null ? "None" : $"{{'DefaultRetention': {Py.Repr(retention)}}}";
}
