// Translated from behavioral/s3/check_move_prefix_within_bucket_leaves_source_empty.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.move-prefix-within-bucket-leaves-source-empty</summary>
[Category("AwsEvaluationSuite")]
public sealed class MovePrefixWithinBucketLeavesSourceEmpty
{
    /// <summary>The seeded set, under the source prefix before the move.</summary>
    private static readonly SortedDictionary<string, string> Seeded = new(StringComparer.Ordinal)
    {
        ["report-2022-q4.csv"] = "id,amount\n1,10\n",
        ["report-2023-h1.csv"] = "id,amount\n2,20\n",
        ["report-2024-q1.csv"] = "id,amount\n3,30\n",
        ["report-2025-q2.csv"] = "id,amount\n4,40\n",
        ["notes-2024.txt"] = "kept\n",
    };

    private const string Source = "source/";
    private const string Dest = "destination/";

    /// <summary>
    /// A prefix move is a copy then a delete of each object: the destination holds every object
    /// with its bytes intact (the server-computed ETag), and the source prefix lists as EMPTY —
    /// KeyCount 0, no Contents key, IsTruncated false — with every moved key unreadable.
    /// </summary>
    [Test]
    [DisplayName("s3.move-prefix-within-bucket-leaves-source-empty")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-mv-");
        await S3Fidelity.TagBucket(s3, bucket, "move-prefix-within-bucket-leaves-source-empty");

        // Seed the source prefix and record the server's own ETag for each object.
        var sourceEtags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, body) in Seeded)
        {
            sourceEtags[name] = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Source + name, ContentBody = body })).ETag;
        }

        // Cardinality FIRST. A loop over an empty listing passes having asserted nothing, which is the
        // most common way a converted check becomes unfalsifiable.
        var listed = await ListKeys(s3, bucket, Source);
        Ensure(
            listed.Count == Seeded.Count,
            $"seeding should have produced {Seeded.Count} objects under {Py.Repr(Source)}; the listing found {Py.Repr(Sorted(listed))}");
        var wantSource = Seeded.Keys.Select(n => Source + n).ToHashSet(StringComparer.Ordinal);
        Ensure(listed.SetEquals(wantSource), $"the seeded key set is {Py.Repr(Sorted(listed))}, expected {Py.Repr(Sorted(wantSource))}");

        // The act: copy every object to the destination prefix, then delete the original.
        foreach (var name in Seeded.Keys)
        {
            await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = Source + name, DestinationBucket = bucket, DestinationKey = Dest + name });
        }

        foreach (var name in Seeded.Keys)
        {
            await s3.DeleteObjectAsync(bucket, Source + name);
        }

        // 1. the destination is complete, and the BYTES survived — compared through the ETag the server
        //    computed for the source, so this is not a check of what we just wrote.
        var moved = await S3Fidelity.Poll(ctx, () => ListKeys(s3, bucket, Dest), ks => ks.Count == Seeded.Count);
        var wantDest = Seeded.Keys.Select(n => Dest + n).ToHashSet(StringComparer.Ordinal);
        Ensure(moved.SetEquals(wantDest), $"the destination holds {Py.Repr(Sorted(moved))}, expected {Py.Repr(Sorted(wantDest))}");
        foreach (var (name, body) in Seeded)
        {
            var head = await s3.GetObjectMetadataAsync(bucket, Dest + name);
            Ensure(
                head.ETag == sourceEtags[name],
                $"{Py.Repr(Dest + name)} has ETag {Py.Repr(head.ETag)}; the source object's was {Py.Repr(sourceEtags[name])}, so the copy did not preserve the bytes");
            Ensure(
                head.ContentLength == body.Length,
                $"{Py.Repr(Dest + name)} reports ContentLength {Py.Repr(head.ContentLength)}, expected {body.Length}");
        }

        // 2. the source prefix is EMPTY — the count, the key set, and the ABSENCE of Contents.
        var emptied = await S3Fidelity.Poll(
            ctx,
            () => s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = Source }),
            r => r.KeyCount == 0);
        Ensure(emptied.KeyCount == 0, $"after the move {Py.Repr(Source)} reports KeyCount {Py.Repr(emptied.KeyCount)}, expected 0");
        // The .NET SDK reports an absent Contents and an empty one alike; the page is read off the wire.
        var raw = await S3Listing.Get(ctx, bucket, "list-type=2&prefix=" + Uri.EscapeDataString(Source));
        Ensure(
            !raw.Has("Contents"),
            $"an empty prefix listing carries a Contents key holding {Py.Repr(raw.Keys())}; real AWS OMITS the member entirely, and an emulator that returns an empty list has changed the response shape");
        Ensure(emptied.IsTruncated == false, $"an empty listing reports IsTruncated {Py.Repr(emptied.IsTruncated)}, expected False");

        // 3. and the objects are gone from the data plane, not merely from the listing.
        var exc = await S3Fidelity.Error(
            () => s3.GetObjectAsync(bucket, Source + "report-2022-q4.csv"),
            "the call under test succeeded; real AWS rejects it, so accepting it is the finding");
        Ensure(exc.Code == "NoSuchKey", $"reading a moved-away object returned {Py.Repr(exc.Code)}, expected NoSuchKey");
        Ensure(exc.Message == "The specified key does not exist.", $"expected the exact NoSuchKey message AWS returns, got {Py.Repr(exc.Message)}");
    }

    private static async Task<HashSet<string>> ListKeys(IAmazonS3 s3, string bucket, string prefix) =>
        (await S3CoreFidelity.ListAllKeys(s3, bucket, prefix)).ToHashSet(StringComparer.Ordinal);

    private static List<string> Sorted(IEnumerable<string> keys) => [.. keys.Order(StringComparer.Ordinal)];
}
