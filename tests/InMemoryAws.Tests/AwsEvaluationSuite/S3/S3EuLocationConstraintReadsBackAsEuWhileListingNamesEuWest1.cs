// Translated from behavioral/s3/check_s3_eu_location_constraint_reads_back_as_eu_while_listing_names_eu_west_1.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-eu-location-constraint-reads-back-as-eu-while-listing-names-eu-west-1</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3EuLocationConstraintReadsBackAsEuWhileListingNamesEuWest1
{
    private const string Check = "s3-eu-location-constraint-reads-back-as-eu-while-listing-names-eu-west-1";

    /// <summary>Region-pinned: the legacy "EU" location constraint exists only for eu-west-1.</summary>
    private const string EuRegion = "eu-west-1";

    /// <summary>
    /// A bucket created with the legacy LocationConstraint "EU" reads back "EU" from GetBucketLocation
    /// while ListBuckets and HeadBucket name its region eu-west-1, as for one created with "eu-west-1".
    /// </summary>
    [Test]
    [DisplayName("s3.s3-eu-location-constraint-reads-back-as-eu-while-listing-names-eu-west-1")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3Client(EuRegion);
        var tok = FidelityContext.UniqueName("sim2real-euloc-");
        var legacy = await NewNamedBucket(ctx, s3, $"{tok}-eu", "EU");
        var modern = await NewNamedBucket(ctx, s3, $"{tok}-west", EuRegion);

        // GetBucketLocation is read off the wire: the .NET SDK maps the constraint onto its own region names.
        var locations = new Dictionary<string, string?>();
        foreach (var b in new[] { legacy, modern })
        {
            locations[b] = (await S3TxtSimEstate.Location(ctx, EuRegion, b)).Constraint;
        }

        Ensure(
            Py.Equal(locations, new Dictionary<string, string?> { [legacy] = "EU", [modern] = EuRegion }),
            $"GetBucketLocation must echo the constraint each bucket was created with; got {Py.Repr(locations)}");
        var listed = ((await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = tok })).Buckets ?? [])
            .ToDictionary(b => b.BucketName, b => b.BucketRegion);
        Ensure(listed.Count == 2, $"both buckets list under the prefix not met within 60.0s; last result: {Py.Repr(listed)}");
        Ensure(
            Py.Equal(listed, new Dictionary<string, string?> { [legacy] = EuRegion, [modern] = EuRegion }),
            $"ListBuckets must name the region, not the legacy constraint, for both; got {Py.Repr(listed)}");
        var heads = new Dictionary<string, string?>();
        foreach (var b in new[] { legacy, modern })
        {
            heads[b] = (await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = b })).BucketRegion;
        }

        Ensure(
            Py.Equal(heads, new Dictionary<string, string?> { [legacy] = EuRegion, [modern] = EuRegion }),
            $"HeadBucket must name eu-west-1 for both buckets; got {Py.Repr(heads)}");
    }

    /// <summary><c>_new_named_bucket(ctx, s3, name, constraint)</c>: CreateBucket with that LocationConstraint, tagged, deleted at cleanup.</summary>
    private static async Task<string> NewNamedBucket(FidelityContext ctx, IAmazonS3 s3, string name, string constraint)
    {
        await s3.PutBucketAsync(new PutBucketRequest
        {
            BucketName = name,
            UseClientRegion = false,
            PutBucketConfiguration = new PutBucketConfiguration { LocationConstraint = new BucketLocationConstraint(constraint) },
        });
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real-check", Value = Check }] });
        return name;
    }
}
