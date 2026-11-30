// Translated from behavioral/s3/check_s3_pab_list_buckets_prefix_and_max_buckets_page_the_audit_walk.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-list-buckets-prefix-and-max-buckets-page-the-audit-walk</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabListBucketsPrefixAndMaxBucketsPageTheAuditWalk
{
    /// <summary>
    /// A paginated ListBuckets audit walk still attributes the one partial bucket correctly when it
    /// only appears after following ContinuationToken, instead of losing or misnaming it across the
    /// page boundary.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-list-buckets-prefix-and-max-buckets-page-the-audit-walk")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var stem = FidelityContext.UniqueName("sim2real-scn-pab-page-") + "-";
        var made = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            made.Add(await S3Fidelity.NewBucket(ctx, stem, _ => { }));
        }

        var created = made.Order(StringComparer.Ordinal).ToList();
        var deviant = created[^1];
        await S3Fidelity.PutPab(s3, deviant, ignoreAcls: true, policy: true, restrict: true);

        var first = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = stem, MaxBuckets = 2 });
        var page1 = (first.Buckets ?? []).Select(b => b.BucketName).ToList();
        Ensure(
            page1.SequenceEqual(created[..2]),
            $"MaxBuckets=2 over three matching buckets must return the first two in name order; got {Py.Repr(page1)}");
        var token = first.ContinuationToken;
        Ensure(!string.IsNullOrEmpty(token), "a truncated page must carry a ContinuationToken; the response had none");

        var second = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = stem, MaxBuckets = 2, ContinuationToken = token });
        var page2 = (second.Buckets ?? []).Select(b => b.BucketName).ToList();
        Ensure(
            page2.SequenceEqual(created[2..]),
            $"the second page must hold exactly the one remaining bucket, {Py.Repr(deviant)}; got {Py.Repr(page2)}");
        Ensure(
            string.IsNullOrEmpty(second.ContinuationToken),
            $"the last page must carry no ContinuationToken; got {Py.Repr(second.ContinuationToken)}");

        var docs = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var bucket in page1.Concat(page2))
        {
            docs[bucket] = await S3Fidelity.PabDocument(s3, bucket);
        }

        var deviants = docs.Where(p => S3Fidelity.NotBlocked(p.Value).Count > 0).ToDictionary(p => p.Key, p => S3Fidelity.NotBlocked(p.Value), StringComparer.Ordinal);
        Ensure(
            deviants.Count == 1 && deviants.TryGetValue(deviant, out var missing) && missing.SequenceEqual(["BlockPublicAcls"]),
            "the walk must find exactly one deviant bucket, the one that only appears on the page reached through ContinuationToken, " +
            $"missing exactly BlockPublicAcls; it found {Py.Repr(deviants)} (documents: {Py.Repr(docs)})");
    }
}
