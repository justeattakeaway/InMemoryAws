// Translated from behavioral/s3/check_s3_analytics_xacct_put_rejected_for_an_empty_bucket_account_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-analytics-xacct-put-rejected-for-an-empty-bucket-account-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AnalyticsXacctPutRejectedForAnEmptyBucketAccountId
{
    /// <summary>The foreign account the export declares.</summary>
    private static readonly string Foreign = new('1', 12);

    /// <summary>The exact message real AWS returns with the MalformedXML refusal.</summary>
    private const string MalformedXmlMessage = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>
    /// An explicit empty-string BucketAccountId is MalformedXML and stores nothing — present-but-empty
    /// is invalid, unlike omitting the member — while a well-formed foreign id and an omitted one both
    /// still write, and the cross-account predicate still tells the two controls apart.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-analytics-xacct-put-rejected-for-an-empty-bucket-account-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var owner = ctx.Account;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-ana-");
        var dest = S3Fidelity.AnalyticsDestinationArn("part");
        var bad = S3Fidelity.AnalyticsExport("Empty", dest, account: string.Empty);

        // The .NET SDK leaves an empty BucketAccountId out of the request, so the document goes as written.
        var error = await S3Fidelity.PutAnalyticsRaw(ctx, bucket, "Empty", S3Fidelity.AnalyticsXml(bad))
            ?? throw Fail("the call succeeded where real AWS rejects it");
        Ensure(
            (error.Code, error.Message) == ("MalformedXML", MalformedXmlMessage),
            $"an empty-string BucketAccountId must be rejected MalformedXML with S3's own message; got {Py.Repr((error.Code, error.Message))}");
        var afterReject = await S3Fidelity.AnalyticsIds(s3, bucket);
        Ensure(afterReject.Count == 0, $"the rejected write must store nothing; the bucket lists {Py.Repr(afterReject)}");

        // Positive controls on the same bucket: a well-formed foreign id and an omitted member both write,
        // and the predicate must still select only the foreign one.
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("Foreign", dest, account: Foreign));
        await S3Fidelity.PutAnalytics(s3, bucket, S3Fidelity.AnalyticsExport("Unstated", dest));
        var listed = await S3Fidelity.AnalyticsConfigs(s3, bucket);
        var listedIds = listed.Select(c => c.AnalyticsId).Order(StringComparer.Ordinal).ToList();
        Ensure(listedIds.SequenceEqual(["Foreign", "Unstated"]), $"only the two valid controls must be stored; the bucket lists {Py.Repr(listedIds)}");
        var hits = S3Fidelity.CrossAccount(listed, owner);
        Ensure(
            hits.SequenceEqual([("Foreign", Foreign)]),
            "the cross-account predicate (BucketAccountId present and not the owner) must select only the " +
            $"foreign control; it selected {Py.Repr(hits)} from {Py.Repr(listed.Select(S3Fidelity.Boto).ToList())}");
    }
}
