// Translated from behavioral/s3/check_undelimited_listing_is_flat_and_omits_common_prefixes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.undelimited-listing-is-flat-and-omits-common-prefixes</summary>
[Category("AwsEvaluationSuite")]
public sealed class UndelimitedListingIsFlatAndOmitsCommonPrefixes
{
    private static readonly string[] Seed = ["documents/sample.txt", "documents/archive/old.txt", "readme.txt"];

    /// <summary>
    /// Without a Delimiter the listing is flat: every key in Contents, no CommonPrefixes, no echoed Delimiter.
    /// Directories exist only when a delimiter asks for them; an emulator that precomputes them anyway is caught here.
    /// </summary>
    /// <remarks>
    /// The .NET SDK reads an absent <c>CommonPrefixes</c> or <c>Delimiter</c> as it reads an empty one, so
    /// their absence is read off the wire, from the same listing request.
    /// </remarks>
    [Test]
    [DisplayName("s3.undelimited-listing-is-flat-and-omits-common-prefixes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");
        foreach (var key in Seed)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "x" });
        }

        var flat = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket });
        var keys = (flat.S3Objects ?? []).Select(o => o.Key).ToList();
        var sorted = Seed.Order(StringComparer.Ordinal).ToList();
        Ensure(keys.SequenceEqual(sorted), $"expected every key {Py.Repr(sorted)}, got {Py.Repr(keys)}");
        Ensure(flat.KeyCount == Seed.Length, $"KeyCount={Py.Repr(flat.KeyCount)}, expected {Seed.Length}");
        var raw = await S3CoreFidelity.RawBucketSubresource(ctx, bucket, "list-type=2");
        Ensure(
            !raw.Contains("<CommonPrefixes>", StringComparison.Ordinal),
            $"an undelimited listing carried CommonPrefixes={Py.Repr(flat.CommonPrefixes)}; the member must be absent");
        Ensure(!raw.Contains("<Delimiter>", StringComparison.Ordinal), $"no delimiter was sent, yet the response echoes {Py.Repr(flat.Delimiter)}");

        var delimited = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" });
        var prefixes = delimited.CommonPrefixes ?? [];
        Ensure(prefixes.SequenceEqual(["documents/"]), $"the same bucket with Delimiter='/' must roll up to ['documents/'], got {Py.Repr(prefixes)}");
    }
}
