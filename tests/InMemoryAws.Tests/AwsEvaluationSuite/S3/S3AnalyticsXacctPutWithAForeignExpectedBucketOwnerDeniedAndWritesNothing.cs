// Translated from behavioral/s3/check_s3_analytics_xacct_put_with_a_foreign_expected_bucket_owner_denied_and_writes_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-put-with-a-foreign-expected-bucket-owner-denied-and-writes-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctPutWithAForeignExpectedBucketOwnerDeniedAndWritesNothing
{
    private const string CfgId = "CrossAccountExport";

    /// <summary>
    /// ExpectedBucketOwner on analytics calls is checked against the bucket's owner, not the export's
    /// BucketAccountId: naming the export's foreign account is AccessDenied and stores nothing, while
    /// the owner's own id stores and lists the foreign export verbatim.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-put-with-a-foreign-expected-bucket-owner-denied-and-writes-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-ebo-");
        var mine = ctx.Account;
        const string foreign = "111122223333";
        var cfg = S3Fidelity.AnalyticsExport(CfgId, $"arn:aws:s3:::{FidelityContext.UniqueName("sim2real-scn-ana-dst-")}", foreign);

        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutAnalytics(s3, bucket, cfg, expectedBucketOwner: foreign),
            "the call succeeded where AWS refuses it");
        var err = (error.Code, (int)error.StatusCode, error.Message);
        Ensure(
            err == ("AccessDenied", 403, "Access Denied"),
            "a put guarded by the export's foreign account as ExpectedBucketOwner must be 403 " +
            $"AccessDenied 'Access Denied'; got {Py.Repr(err)}");
        var after = await S3Fidelity.ListAnalyticsPage(s3, bucket);
        Ensure(
            after.AnalyticsConfigurationList is null,
            $"the denied put must store nothing; the list holds {Py.Repr(after.AnalyticsConfigurationList?.Select(S3Fidelity.Boto).ToList())}");

        await S3Fidelity.PutAnalytics(s3, bucket, cfg, expectedBucketOwner: mine);
        var listed = await S3Fidelity.ListAnalyticsPage(s3, bucket, expectedBucketOwner: mine);
        var listedDocs = (listed.AnalyticsConfigurationList ?? throw Fail("KeyError: 'AnalyticsConfigurationList'")).Select(S3Fidelity.Boto).ToList();
        Ensure(
            Py.Equal(listedDocs, new[] { S3Fidelity.Boto(cfg) }),
            "with the owner's id the put must land and list verbatim, foreign BucketAccountId included; " +
            $"got {Py.Repr(listedDocs)}");
        error = await S3Fidelity.Error(
            () => S3Fidelity.ListAnalyticsPage(s3, bucket, expectedBucketOwner: foreign),
            "the call succeeded where AWS refuses it");
        err = (error.Code, (int)error.StatusCode, error.Message);
        Ensure(
            err == ("AccessDenied", 403, "Access Denied"),
            "listing with the foreign account as ExpectedBucketOwner must be 403 AccessDenied " +
            $"'Access Denied'; got {Py.Repr(err)}");
    }
}
