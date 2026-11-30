// Translated from behavioral/s3/check_copy_object_of_a_folder_marker_copies_only_the_marker.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-of-a-folder-marker-copies-only-the-marker</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectOfAFolderMarkerCopiesOnlyTheMarker
{
    /// <summary>
    /// CopyObject on a folder's zero-byte marker key copies that one object: nothing stored
    /// under the folder follows it, and each child reaches the new prefix only through its own copy.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-of-a-folder-marker-copies-only-the-marker")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-cpdir-");
        (string Key, byte[] Body)[] children = [("drafts/q1.txt", "first quarter"u8.ToArray()), ("drafts/deep/q2.txt", "second quarter"u8.ToArray())];
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "drafts/", InputStream = new MemoryStream([]) });
        foreach (var (key, body) in children)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });
        }

        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = "drafts/", DestinationBucket = bucket, DestinationKey = "published/" });
        var (copied, _) = await Under(s3, bucket, "published/");
        Ensure(copied.SequenceEqual([("published/", 0L)]), $"copying the folder marker left {Repr(copied)} under published/, expected only the marker");
        var (_, nested) = await Under(s3, bucket, "published/", "/");
        Ensure(nested.Count == 0, $"the copied folder shows sub-folders {Py.Repr(nested)}");
        var (source, _) = await Under(s3, bucket, "drafts/");
        var wantSource = children.Select(c => (c.Key, (long)c.Body.Length)).Prepend(("drafts/", 0L)).OrderBy(e => e.Item1, StringComparer.Ordinal).ToList();
        Ensure(source.SequenceEqual(wantSource), $"the source folder now lists {Repr(source)}, expected {Repr(wantSource)}");

        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = "drafts/q1.txt", DestinationBucket = bucket, DestinationKey = "published/q1.txt" });
        var (after, _) = await Under(s3, bucket, "published/");
        Ensure(after.SequenceEqual([("published/", 0L), ("published/q1.txt", (long)children[0].Body.Length)]), $"after copying one child, published/ lists {Repr(after)}");
        var read = await S3Fidelity.GetBytes(s3, bucket, "published/q1.txt");
        Ensure(read.SequenceEqual(children[0].Body), $"the copied child read back as {Py.Repr(read)}");
    }

    /// <summary><c>_under(s3, bucket, prefix, delimiter)</c>: (keys with sizes, common prefixes) listed under <paramref name="prefix"/>, every page read.</summary>
    private static async Task<(List<(string Key, long Size)> Keys, List<string> Prefixes)> Under(IAmazonS3 s3, string bucket, string prefix, string? delimiter = null)
    {
        var keys = new List<(string, long)>();
        var prefixes = new List<string>();
        string? token = null;
        do
        {
            var page = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = prefix, Delimiter = delimiter, ContinuationToken = token });
            keys.AddRange((page.S3Objects ?? []).Select(o => (o.Key, o.Size ?? 0)));
            prefixes.AddRange(page.CommonPrefixes ?? []);
            token = page.NextContinuationToken;
        }
        while (!string.IsNullOrEmpty(token));
        return ([.. keys.OrderBy(k => k.Item1, StringComparer.Ordinal)], [.. prefixes.Order(StringComparer.Ordinal)]);
    }

    private static string Repr(IEnumerable<(string Key, long Size)> entries) =>
        "[" + string.Join(", ", entries.Select(e => $"({Py.Repr(e.Key)}, {e.Size})")) + "]";
}
