// Translated from behavioral/s3/check_s3_old_buckets_prefix_filter_echoes_prefix_and_narrows_the_listing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-prefix-filter-echoes-prefix-and-narrows-the-listing</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsPrefixFilterEchoesPrefixAndNarrowsTheListing
{
    /// <summary>
    /// ListBuckets(Prefix=p) returns only names starting with p (not substring matches) and echoes p;
    /// a prefix matching nothing returns an empty Buckets list, still echoing p, with no token.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-prefix-filter-echoes-prefix-and-narrows-the-listing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Client("us-east-1");
        var tok = FidelityContext.UniqueName("sim2real-scn-oldb-px-");
        var region = Regional(ctx);
        var inside = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            inside.Add(await NewBucket(ctx, $"{tok}-in{i}", region, exact: true));
        }

        inside.Sort(StringComparer.Ordinal);
        // Same token, but the token is in the MIDDLE of the name: a substring filter would keep it.
        var outside = await NewBucket(ctx, $"sim2real-scn-oldb-pz-{tok[^12..]}-in", region, exact: true);

        var resp = await Poll(
            () => s3.ListBucketsAsync(new ListBucketsRequest { Prefix = $"{tok}-in" }),
            r => (r.Buckets ?? []).Count >= 2,
            timeoutS: 60.0,
            description: "the two prefixed buckets list");
        var names = resp.Buckets.Select(b => b.BucketName).ToList();
        Ensure(names.SequenceEqual(inside), $"Prefix must select exactly {Py.Repr(inside)}; got {Py.Repr(names)}");
        Ensure(!names.Contains(outside), $"{Py.Repr(outside)} contains the token but does not START with the prefix");
        Ensure(resp.Prefix == $"{tok}-in", $"the response must echo the prefix; got {Py.Repr(resp.Prefix)}");

        var absent = FidelityContext.UniqueName("sim2real-scn-oldb-none-");
        var empty = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = absent });
        // The .NET SDK reports an absent Buckets element as an empty list too, so the document is read.
        var document = await S3CoreFidelity.RawBucketSubresource(ctx, string.Empty, "prefix=" + Uri.EscapeDataString(absent));
        var xml = System.Xml.Linq.XElement.Parse(document);
        var buckets = xml.Element(S3Fidelity.S3Xml + "Buckets");
        Ensure(
            buckets is not null && !buckets.HasElements && (empty.Buckets ?? []).Count == 0,
            $"a prefix matching nothing must return an empty Buckets list, present; got {Py.Repr(document)}");
        Ensure(empty.Prefix == absent, $"the empty listing must still echo the prefix; got {Py.Repr(empty.Prefix)}");
        Ensure(
            xml.Element(S3Fidelity.S3Xml + "ContinuationToken") is null && empty.ContinuationToken is null,
            $"an empty listing has nothing to continue; got {Py.Repr(empty.ContinuationToken)}");
    }
}
