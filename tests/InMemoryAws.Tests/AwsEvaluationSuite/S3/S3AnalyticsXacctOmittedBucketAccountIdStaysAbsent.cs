// Translated from behavioral/s3/check_s3_analytics_xacct_omitted_bucket_account_id_stays_absent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-omitted-bucket-account-id-stays-absent</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctOmittedBucketAccountIdStaysAbsent
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>
    /// An export that omits BucketAccountId reads back WITHOUT one — not filled in with the owner.
    /// The control, an explicit owner-account declaration, must still be reported, so a store that never
    /// returns the member at all fails too.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-omitted-bucket-account-id-stays-absent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var owner = ctx.Account;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("omit");

        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("NoAccount", dest));
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("OwnerAccount", dest, account: owner));

        var byId = await S3Fidelity.AnalyticsById(s3, bucket);
        var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(["NoAccount", "OwnerAccount"]), $"the bucket must list exactly the two configurations written; it lists {Py.Repr(ids)}");

        var omitted = S3Fidelity.AnalyticsDestinationOf(byId["NoAccount"]);
        Ensure(
            !omitted.ContainsKey("BucketAccountId"),
            "an export written WITHOUT BucketAccountId must read back without the member — not with the " +
            $"owner's account filled in, not with a null; the destination reads {Py.Repr(omitted)}");
        var members = omitted.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(
            members.SequenceEqual(["Bucket", "Format"]),
            $"the omitted-account destination must carry exactly Bucket and Format; got {Py.Repr(members)}");

        var explicitDestination = S3Fidelity.AnalyticsDestinationOf(byId["OwnerAccount"]);
        Ensure(
            Equals(explicitDestination.GetValueOrDefault("BucketAccountId"), owner),
            "the control: an export declaring the OWNER's account explicitly must report it, so the " +
            "absence above is an omission preserved and not a member the store never returns; the " +
            $"destination reads {Py.Repr(explicitDestination)}");
    }
}
