// Translated from behavioral/s3/check_delimiter_listing_returns_immediate_prefixes_only.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Listing;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delimiter-listing-returns-immediate-prefixes-only</summary>
[Category("AwsEvaluationSuite")]
public sealed class DelimiterListingReturnsImmediatePrefixesOnly
{
    /// <summary>
    /// The estate's seeded object (verbatim) plus three keys that make "immediate" discriminating: a
    /// second-level key under the same prefix, a three-level key under another, and a root object.
    /// </summary>
    private static readonly (string Key, string Body)[] Seed =
    [
        ("documents/sample.txt", "Hello world!!."),
        ("documents/archive/old.txt", "older"),
        ("media/photos/2024/a.jpg", "jpeg"),
        ("readme.txt", "root"),
    ];

    /// <summary>
    /// Delimiter='/' groups nested keys by their FIRST path segment, keeping root keys in Contents.
    ///
    /// Two independent prefix groups, one nested three levels deep, must each collapse correctly, and
    /// KeyCount must sum the resulting prefixes and keys without the groups bleeding into each other.
    /// </summary>
    [Test]
    [DisplayName("s3.delimiter-listing-returns-immediate-prefixes-only")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");
        await S3Fidelity.TagBucket(s3, bucket, "true", "sim2real-behav");
        foreach (var (key, body) in Seed)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = body });
        }

        var resp = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" });
        Ensure(
            Prefixes(resp).SequenceEqual(["documents/", "media/"]),
            $"immediate subdirectories should be ['documents/', 'media/'] in UTF-8 order, got {Py.Repr(Prefixes(resp))}");
        Ensure(Keys(resp).SequenceEqual(["readme.txt"]), $"only the root object belongs in Contents; got {Py.Repr(Keys(resp))}");
        var deeper = Prefixes(resp).Where(p => p.Count(c => c == '/') > 1).ToList();
        Ensure(deeper.Count == 0, $"a delimiter listing surfaced deeper prefixes {Py.Repr(deeper)}");
        Ensure(resp.KeyCount == 3, $"KeyCount must be 2 prefixes + 1 key = 3, got {Py.Repr(resp.KeyCount)}");

        // The flat listing still holds every key, so the grouping hid nothing.
        var flat = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket });
        var sorted = Seed.Select(s => s.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(
            Keys(flat).SequenceEqual(sorted),
            $"the undelimited listing returned {Py.Repr(Keys(flat))}, expected every seeded key {Py.Repr(sorted)}");
    }
}
