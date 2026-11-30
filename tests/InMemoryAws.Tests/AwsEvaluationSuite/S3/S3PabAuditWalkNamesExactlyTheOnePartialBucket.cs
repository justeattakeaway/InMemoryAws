// Translated from behavioral/s3/check_s3_pab_audit_walk_names_exactly_the_one_partial_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-audit-walk-names-exactly-the-one-partial-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabAuditWalkNamesExactlyTheOnePartialBucket
{
    /// <summary>
    /// Walking ListBuckets and reading each bucket's block singles out the one partial bucket. Of four
    /// buckets, the one whose four PublicAccessBlock members are not all True is named with its False
    /// member; a shared or last-written block document misnames or misses it.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-audit-walk-names-exactly-the-one-partial-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var stem = FidelityContext.UniqueName("sim2real-scn-pab-walk-") + "-";
        var created = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            created.Add(await S3Fidelity.NewBucket(ctx, stem, _ => { }));
        }

        var deviantBucket = created[2];
        await S3Fidelity.PutPab(s3, deviantBucket, ignoreAcls: true, policy: true, restrict: true);

        var (names, _) = await ListPrefixed(s3, stem);
        var sortedNames = names.Order(StringComparer.Ordinal).ToList();
        var sortedCreated = created.Order(StringComparer.Ordinal).ToList();
        Ensure(
            sortedNames.SequenceEqual(sortedCreated),
            $"ListBuckets under the run's prefix must return exactly the four buckets created; got {Py.Repr(sortedNames)} for {Py.Repr(sortedCreated)}");

        var docs = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            docs[name] = await S3Fidelity.PabDocument(s3, name);
        }

        var deviants = docs.Where(p => S3Fidelity.NotBlocked(p.Value).Count > 0).ToDictionary(p => p.Key, p => S3Fidelity.NotBlocked(p.Value), StringComparer.Ordinal);
        Ensure(
            deviants.Count == 1 && deviants.TryGetValue(deviantBucket, out var missing) && missing.SequenceEqual(["BlockPublicAcls"]),
            $"the walk must find exactly one deviant bucket, missing exactly BlockPublicAcls; it found {Py.Repr(deviants)} (documents: {Py.Repr(docs)})");
    }

    /// <summary>
    /// <c>_list_prefixed(s3, prefix)</c>: every bucket name ListBuckets returns under Prefix, following
    /// ContinuationToken; returns (names, pages).
    /// </summary>
    private static async Task<(List<string> Names, int Pages)> ListPrefixed(IAmazonS3 s3, string prefix, int pageSize = 1000)
    {
        var names = new List<string>();
        var pages = 0;
        string? token = null;
        while (true)
        {
            var response = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = prefix, MaxBuckets = pageSize, ContinuationToken = token });
            pages++;
            names.AddRange((response.Buckets ?? []).Select(b => b.BucketName));
            token = response.ContinuationToken;
            if (string.IsNullOrEmpty(token))
            {
                return (names, pages);
            }
        }
    }
}
