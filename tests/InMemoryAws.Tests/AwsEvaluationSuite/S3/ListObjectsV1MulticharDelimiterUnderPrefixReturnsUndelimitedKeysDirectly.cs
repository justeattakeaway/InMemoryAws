// Translated from behavioral/s3/check_list_objects_v1_multichar_delimiter_under_prefix_returns_undelimited_keys_directly.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-objects-v1-multichar-delimiter-under-prefix-returns-undelimited-keys-directly</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListObjectsV1MulticharDelimiterUnderPrefixReturnsUndelimitedKeysDirectly
{
    private const string Prefix = "logs/";
    private const string Delim = "--";

    /// <summary>Keys under the prefix whose remainder holds no "--": returned as they are, even with "-" or "/".</summary>
    private static readonly string[] Direct = ["logs/a-b.txt", "logs/plain", "logs/x/y-z"];

    /// <summary>Keys whose remainder holds "--": each rolls up to the prefix through its first "--".</summary>
    private static readonly Dictionary<string, string> Rolled = new(StringComparer.Ordinal)
    {
        ["logs/--lead"] = "logs/--",
        ["logs/a--b/1.txt"] = "logs/a--",
        ["logs/a--c"] = "logs/a--",
        ["logs/q--r--s"] = "logs/q--",
    };

    private static readonly string[] Outside = ["other--z", "logsx/y"];

    /// <summary>
    /// ListObjects with a prefix and a two-character delimiter returns each key whose remainder
    /// lacks the whole delimiter directly, and groups the rest by their first delimiter occurrence.
    /// </summary>
    [Test]
    [DisplayName("s3.list-objects-v1-multichar-delimiter-under-prefix-returns-undelimited-keys-directly")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-delimlist-");
        await S3Fidelity.TagBucket(s3, bucket, "list-objects-v1-multichar-delimiter-under-prefix-returns-undelimited-keys-directly");
        foreach (var key in Direct.Concat(Rolled.Keys).Concat(Outside).Order(StringComparer.Ordinal))
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = key });
        }

        var (keys, rolled, first) = await V1Listing(s3, bucket);
        Ensure(first.Prefix == Prefix, $"Prefix echoed {Py.Repr(first.Prefix)}");
        Ensure(first.Delimiter == Delim, $"Delimiter echoed {Py.Repr(first.Delimiter)}");
        var sortedKeys = keys.Order(StringComparer.Ordinal).ToList();
        var sortedDirect = Direct.Order(StringComparer.Ordinal).ToList();
        Ensure(sortedKeys.SequenceEqual(sortedDirect), $"keys returned directly were {Py.Repr(sortedKeys)}; expected {Py.Repr(sortedDirect)}");
        Ensure(keys.Count == keys.Distinct(StringComparer.Ordinal).Count(), $"a key was returned twice: {Py.Repr(keys)}");
        var wantRolled = Rolled.Values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var sortedRolled = rolled.Order(StringComparer.Ordinal).ToList();
        Ensure(sortedRolled.SequenceEqual(wantRolled), $"CommonPrefixes were {Py.Repr(sortedRolled)}; expected {Py.Repr(wantRolled)}");
        Ensure(rolled.Count == rolled.Distinct(StringComparer.Ordinal).Count(), $"a common prefix repeated: {Py.Repr(rolled)}");

        // Each direct key is readable as listed, and each rolled-up key is stored though not listed.
        foreach (var key in Direct.Concat(Rolled.Keys).Order(StringComparer.Ordinal))
        {
            var body = await S3Fidelity.GetBytes(s3, bucket, key);
            Ensure(body.SequenceEqual(System.Text.Encoding.UTF8.GetBytes(key)), $"{Py.Repr(key)} read back {Py.Repr(body)}");
        }

        var v2 = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = Prefix, Delimiter = Delim });
        var v2Keys = S3Listing.Keys(v2).Order(StringComparer.Ordinal).ToList();
        var v2Rolled = S3Listing.Prefixes(v2).Order(StringComparer.Ordinal).ToList();
        Ensure(
            v2Keys.SequenceEqual(sortedKeys) && v2Rolled.SequenceEqual(sortedRolled),
            $"ListObjectsV2 grouped {Py.Repr((v2Keys, v2Rolled))}; ListObjects {Py.Repr((sortedKeys, sortedRolled))}");
    }

    /// <summary><c>_v1_listing(s3, bucket)</c>: every key and common prefix ListObjects returns, across pages, and the first page.</summary>
    private static async Task<(List<string> Keys, List<string> Rolled, ListObjectsResponse First)> V1Listing(IAmazonS3 s3, string bucket)
    {
        var keys = new List<string>();
        var rolled = new List<string>();
        ListObjectsResponse? first = null;
        var request = new ListObjectsRequest { BucketName = bucket, Prefix = Prefix, Delimiter = Delim };
        while (true)
        {
            var page = await s3.ListObjectsAsync(request);
            first ??= page;
            keys.AddRange(S3Listing.Keys(page));
            rolled.AddRange(S3Listing.Prefixes(page));
            if (page.IsTruncated != true)
            {
                return (keys, rolled, first);
            }

            request.Marker = page.NextMarker;
        }
    }
}
