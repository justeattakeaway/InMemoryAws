// Translated from behavioral/s3/check_list_object_versions_url_encoding_type_encodes_keys_markers_and_delete_markers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Listing;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-object-versions-url-encoding-type-encodes-keys-markers-and-delete-markers</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListObjectVersionsUrlEncodingTypeEncodesKeysMarkersAndDeleteMarkers
{
    private static readonly string[] Keys = ["my docs/a b.txt", "plain/x.txt", "trash can/old.txt"];
    private const string Gone = "trash can/old.txt";

    /// <summary>
    /// ListObjectVersions with EncodingType=url form-encodes version keys, delete-marker keys, Prefix,
    /// KeyMarker and NextKeyMarker, so a version walk resuming from a marker must decode it first.
    /// </summary>
    [Test]
    [DisplayName("s3.list-object-versions-url-encoding-type-encodes-keys-markers-and-delete-markers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");
        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");
        foreach (var key in Keys)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "x" });
        }

        await s3.DeleteObjectAsync(bucket, Gone);

        // Control: without an explicit EncodingType the SDK decodes the listing itself.
        var decoded = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket });
        var decodedVersions = (decoded.Versions ?? []).Where(v => v.IsDeleteMarker != true).Select(v => v.Key).ToList();
        var decodedMarkers = (decoded.Versions ?? []).Where(v => v.IsDeleteMarker == true).Select(v => v.Key).ToList();
        Ensure(
            decodedVersions.SequenceEqual(Keys) && decodedMarkers.SequenceEqual([Gone]),
            $"the SDK-decoded version listing should hold {Py.Repr(Keys)} and one delete marker on {Py.Repr(Gone)}; got {Py.Repr((decodedVersions, decodedMarkers))}");

        // With EncodingType=url the .NET SDK decodes the keys again, where botocore leaves them as S3
        // wrote them, so the encoded pages are read off the wire.
        var raw = await Get(ctx, bucket, "versions&encoding-type=url");
        Ensure(raw.Member("EncodingType") == "url", $"the response must echo EncodingType='url', got {Py.Repr(raw.Member("EncodingType"))}");
        string[] want = ["my+docs/a+b.txt", "plain/x.txt", "trash+can/old.txt"];
        Ensure(
            raw.Keys("Version").SequenceEqual(want),
            $"with EncodingType=url every version Key is form-encoded; expected {Py.Repr(want)}, got {Py.Repr(raw.Keys("Version"))}");
        Ensure(
            raw.Keys("DeleteMarker").SequenceEqual(["trash+can/old.txt"]),
            $"the delete marker's Key is encoded like a version's; expected ['trash+can/old.txt'], got {Py.Repr(raw.Keys("DeleteMarker"))}");

        var scoped = await Get(ctx, bucket, "versions&encoding-type=url&prefix=" + Uri.EscapeDataString("trash can/"));
        var got = (scoped.Member("Prefix"), scoped.Keys("Version"), scoped.Keys("DeleteMarker"));
        Ensure(
            got.Item1 == "trash+can/" && got.Item2.SequenceEqual(["trash+can/old.txt"]) && got.Item3.SequenceEqual(["trash+can/old.txt"]),
            $"the echoed Prefix and the keys under it must be encoded; got {Py.Repr(got)}");

        var first = await Get(ctx, bucket, "versions&encoding-type=url&max-keys=1");
        var firstGot = (first.IsTruncated, first.Member("NextKeyMarker"), first.Keys("Version"));
        Ensure(
            firstGot.IsTruncated && firstGot.Item2 == "my+docs/a+b.txt" && firstGot.Item3.SequenceEqual(["my+docs/a+b.txt"]),
            $"a one-entry page must be truncated with an encoded NextKeyMarker; got {Py.Repr(firstGot)}");

        // The request marker is the raw key; only the response is encoded.
        var second = await Get(
            ctx,
            bucket,
            "versions&encoding-type=url&max-keys=1&key-marker=" + Uri.EscapeDataString(Keys[0])
                + "&version-id-marker=" + Uri.EscapeDataString(first.Member("NextVersionIdMarker")!));
        var secondGot = (second.Member("KeyMarker"), second.Keys("Version"));
        Ensure(
            secondGot.Item1 == "my+docs/a+b.txt" && secondGot.Item2.SequenceEqual(["plain/x.txt"]),
            $"resuming from the decoded marker must echo it encoded and continue at the next key; got {Py.Repr(secondGot)}");
    }
}
