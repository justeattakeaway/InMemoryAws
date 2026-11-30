// Translated from behavioral/s3/check_s3_objver_prefix_listing_is_not_an_exact_key_match.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-prefix-listing-is-not-an-exact-key-match</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverPrefixListingIsNotAnExactKeyMatch
{
    /// <summary>
    /// Narrowing the listing with Prefix=prod_data.txt also returns prod_data.txt.bak.
    ///
    /// A prefix is a prefix, not an exact-key filter: a sibling key that merely extends the name is
    /// listed too, and the caller must still select the exact key out of the match set.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-prefix-listing-is-not-an-exact-key-match")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-pfx-");
        var puts = await SeedEstate(ctx, bucket);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = ProdKey + ".bak", InputStream = new MemoryStream("x"u8.ToArray()) });

        var (versions, _) = await AllVersions(s3, bucket, ProdKey);
        var keys = versions.Select(v => v.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(
            keys.SequenceEqual([ProdKey, ProdKey + ".bak"]),
            $"Prefix={Py.Repr(ProdKey)} must match every key that STARTS with it — the key itself and its "
            + $".bak sibling, never archive_data.txt; got {Py.Repr(keys)}");
        var exact = versions.Where(v => v.Key == ProdKey && v.IsLatest == true).Select(v => (v.VersionId, v.Size)).ToList();
        Ensure(
            exact.SequenceEqual([(puts.Prod.VersionId, (long?)ProdBody.Length)]),
            "selecting the exact key out of the prefix listing must yield prod_data.txt's own version and "
            + $"size; got {Py.Repr(exact)}");
    }
}
