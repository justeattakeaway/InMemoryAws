// Translated from behavioral/s3/check_s3_objver_latest_versions_name_the_most_recent_object_and_prod_data_facts.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-latest-versions-name-the-most-recent-object-and-prod-data-facts</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverLatestVersionsNameTheMostRecentObjectAndProdDataFacts
{
    /// <summary>
    /// IsLatest versions name the newest key by LastModified; prod_data's Size and VersionId match.
    ///
    /// Derived values are compared with what PutObject returned and the body's byte length.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-latest-versions-name-the-most-recent-object-and-prod-data-facts")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-drv-");
        var puts = await SeedEstate(ctx, bucket);

        var current = await Latest(s3, bucket);
        Ensure(
            current.Select(v => v.Key).Order(StringComparer.Ordinal).SequenceEqual([ArchiveKey, ProdKey]),
            "each of the two keys must have exactly one IsLatest version; the listing flags "
            + Py.Repr(current.Select(v => (v.Key, v.VersionId)).ToList()));
        var newest = current.MaxBy(v => S3Fidelity.Utc(v.LastModified))!;
        var stamps = current.Select(v => S3Fidelity.Utc(v.LastModified)).Order().ToList();
        Ensure(
            stamps[0] < stamps[1],
            "the two writes were a server-second apart, so their LastModified values must differ; the "
            + $"listing reports {Py.Repr(stamps)}");
        Ensure(
            newest.Key == ArchiveKey,
            "archive_data.txt was written after prod_data.txt, so it is the most recently modified "
            + $"object; the max-LastModified derivation picked {Py.Repr(newest.Key)}");
        Ensure(
            newest.VersionId == puts.Archive.VersionId,
            "the newest object's listed version id must be the one its PutObject returned, "
            + $"{Py.Repr(puts.Archive.VersionId)}; the listing reports {Py.Repr(newest.VersionId)}");
        var prod = current.First(v => v.Key == ProdKey);
        Ensure(
            prod.Size == ProdBody.Length && ProdBody.Length == 37,
            $"prod_data.txt's listed Size must be its byte length, {ProdBody.Length}; got {Py.Repr(prod.Size)}");
        Ensure(
            prod.VersionId == puts.Prod.VersionId,
            "prod_data.txt's listed version id must be the one its PutObject returned, "
            + $"{Py.Repr(puts.Prod.VersionId)}; the listing reports {Py.Repr(prod.VersionId)}");
        Ensure(
            puts.Prod.VersionId != puts.Archive.VersionId,
            $"two writes to a versioned bucket must mint two distinct version ids; both are {Py.Repr(puts.Prod.VersionId)}");
    }
}
