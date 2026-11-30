// Translated from behavioral/s3/check_list_objects_delimiter_rolls_up_to_the_first_occurrence.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-objects-delimiter-rolls-up-to-the-first-occurrence</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListObjectsDelimiterRollsUpToTheFirstOccurrence
{
    /// <summary>Keys holding the delimiter zero, one or several times, at the start, and doubled.</summary>
    private static readonly string[] Keys = ["-lead", "a-b-c.txt", "a-b.txt", "a-z", "ab-c", "ab-d-e", "plain", "x--y"];

    /// <summary>
    /// ListObjects with a delimiter rolls each key up to one CommonPrefixes entry cut just past the
    /// delimiter's first occurrence after the prefix, for a non-slash, a leading and a two-character
    /// delimiter, and lists keys without one in Contents.
    /// </summary>
    [Test]
    [DisplayName("s3.list-objects-delimiter-rolls-up-to-the-first-occurrence")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lsdelim-");
        await S3Fidelity.TagBucket(s3, bucket, "list-objects-delimiter-rolls-up-to-the-first-occurrence");
        foreach (var key in Keys)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = key });
        }

        var flat = await S3CoreFidelity.ListAllKeys(s3, bucket);
        var sorted = Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(flat.SequenceEqual(sorted), $"the undelimited listing read {Py.Repr(flat)}");

        var (prefixes, keys, page) = await Listing(s3, new ListObjectsRequest { BucketName = bucket, Delimiter = "-" });
        Ensure(
            prefixes.SequenceEqual(["-", "a-", "ab-", "x-"]) && keys.SequenceEqual(["plain"]),
            $"Delimiter '-' should roll up to '-', 'a-', 'ab-' and 'x-' and leave 'plain'; got {Py.Repr(prefixes)} and {Py.Repr(keys)}");
        Ensure(page.Delimiter == "-", $"the response echoed Delimiter {Py.Repr(page.Delimiter)}");

        (prefixes, keys, _) = await Listing(s3, new ListObjectsRequest { BucketName = bucket, Prefix = "a-", Delimiter = "-" });
        Ensure(
            prefixes.SequenceEqual(["a-b-"]) && keys.SequenceEqual(["a-b.txt", "a-z"]),
            $"Prefix 'a-' with Delimiter '-' gave prefixes {Py.Repr(prefixes)} and keys {Py.Repr(keys)}; the roll-up starts after the prefix");

        (prefixes, keys, _) = await Listing(s3, new ListObjectsRequest { BucketName = bucket, Delimiter = "--" });
        Ensure(
            prefixes.SequenceEqual(["x--"]) && keys.SequenceEqual(["-lead", "a-b-c.txt", "a-b.txt", "a-z", "ab-c", "ab-d-e", "plain"]),
            $"only 'x--y' holds '--', so Delimiter '--' should give prefix 'x--' and every other key; got prefixes {Py.Repr(prefixes)} and keys {Py.Repr(keys)}");
    }

    /// <summary><c>_listing(s3, bucket, **params)</c>: (CommonPrefixes, Contents keys, raw page) of one ListObjects page.</summary>
    private static async Task<(List<string> Prefixes, List<string> Keys, ListObjectsResponse Page)> Listing(IAmazonS3 s3, ListObjectsRequest request)
    {
        var page = await s3.ListObjectsAsync(request);
        Ensure(page.IsTruncated != true, $"ListObjects (Prefix={Py.Repr(request.Prefix)}, Delimiter={Py.Repr(request.Delimiter)}) was truncated");
        return (S3Listing.Prefixes(page), S3Listing.Keys(page), page);
    }
}
