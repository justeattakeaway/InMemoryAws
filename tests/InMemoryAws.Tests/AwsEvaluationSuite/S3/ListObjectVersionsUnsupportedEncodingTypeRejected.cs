// Translated from behavioral/s3/check_list_object_versions_unsupported_encoding_type_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-object-versions-unsupported-encoding-type-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListObjectVersionsUnsupportedEncodingTypeRejected
{
    private const string Key = "ledger/2024 close & audit (final)+ñ.csv";

    /// <summary>
    /// ListObjectVersions takes only EncodingType=url: another value is refused, while url
    /// percent-encodes the key of every version and delete marker of a versioned object.
    /// </summary>
    [Test]
    [DisplayName("s3.list-object-versions-unsupported-encoding-type-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-verenc-");
        await S3Fidelity.TagBucket(s3, bucket, "list-object-versions-unsupported-encoding-type-rejected");
        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");

        var first = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "draft" })).VersionId;
        var second = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "final" })).VersionId;
        var marker = (await s3.DeleteObjectAsync(bucket, Key)).VersionId;

        var encoded = await Until(
            () => History(ctx, bucket),
            h => h.Versions.Count == 2 && h.Markers.Count == 1,
            "the url-encoded version listing");
        Ensure(encoded.Encoding == "url", $"EncodingType was echoed as {Py.Repr(encoded.Encoding)}");
        var listedKeys = encoded.Versions.Concat(encoded.Markers).Select(v => v.Key).ToHashSet(StringComparer.Ordinal);
        Ensure(listedKeys.Count == 1, $"one key was listed under several spellings: {Py.Repr(listedKeys)}");
        var wireKey = listedKeys.Single();
        Ensure(
            wireKey != Key && S3Fidelity.UnquotePlus(wireKey) == Key,
            $"url encoding produced {Py.Repr(wireKey)}, which is not an encoding of {Py.Repr(Key)}");
        Ensure(
            encoded.Versions.Select(v => v.VersionId).ToHashSet(StringComparer.Ordinal).SetEquals([first, second]),
            "the url-encoded listing does not hold exactly the two written versions");
        Ensure(encoded.Markers.Select(v => v.VersionId).SequenceEqual([marker]), "the url-encoded listing does not hold exactly the one delete marker");

        var got = await S3Fidelity.Error(
            () => s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Encoding = new EncodingType("base64") }),
            "the version listing was accepted instead of refused");
        Ensure(
            (got.Code, got.Message) == ("InvalidArgument", "Invalid Encoding Method specified in Request"),
            $"EncodingType 'base64' must be refused as InvalidArgument with its exact message; got {S3Fidelity.Repr((got.Code, got.Message))}");

        var again = await History(ctx, bucket);
        Ensure(
            again.Encoding == encoded.Encoding && again.Versions.SequenceEqual(encoded.Versions) && again.Markers.SequenceEqual(encoded.Markers),
            $"the version history changed across the refused listing: {Py.Repr(encoded)} became {Py.Repr(again)}");
        var current = await S3Fidelity.HeadError(s3, bucket, Key, "the version listing was accepted instead of refused");
        Ensure(current == ("404", "Not Found"), $"the delete marker no longer hides the key: {S3Fidelity.Repr(current)}");
        using var body = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = first });
        var bytes = await S3Fidelity.ReadBody(body);
        Ensure(bytes.SequenceEqual("draft"u8.ToArray()), $"the first version reads back {Py.Repr(bytes)}");
    }

    /// <summary>
    /// <c>_history(s3, bucket, EncodingType="url")</c>, read off the wire: the .NET SDK decodes the keys
    /// of a listing it asked to be url-encoded, which botocore leaves alone.
    /// </summary>
    private static async Task<VersionHistory> History(FidelityContext ctx, string bucket)
    {
        var page = await S3Listing.Get(ctx, bucket, "versions&encoding-type=url");
        static List<(string Key, string VersionId)> Sorted(IEnumerable<(string Key, string VersionId)> rows) =>
            [.. rows.OrderBy(r => r.Key, StringComparer.Ordinal).ThenBy(r => r.VersionId, StringComparer.Ordinal)];
        var ns = page.Root.Name.Namespace;
        IEnumerable<(string, string)> Rows(string element) =>
            page.Root.Elements(ns + element).Select(e => ((string)e.Element(ns + "Key")!, (string)e.Element(ns + "VersionId")!));
        return new VersionHistory(page.Member("EncodingType"), Sorted(Rows("Version")), Sorted(Rows("DeleteMarker")));
    }

    private static async Task<VersionHistory> Until(Func<Task<VersionHistory>> read, Func<VersionHistory, bool> done, string what)
    {
        var value = await read();
        for (var i = 0; i < 10; i++)
        {
            if (done(value))
            {
                return value;
            }

            await FidelityContext.Current.Delay(TimeSpan.FromSeconds(2));
            value = await read();
        }

        throw Fail($"{what} never converged; last read {Py.Repr(value)}");
    }

    /// <summary><c>_history(...)</c>'s dict: the echoed encoding and the sorted (Key, VersionId) pairs.</summary>
    private sealed record VersionHistory(string? Encoding, List<(string Key, string VersionId)> Versions, List<(string Key, string VersionId)> Markers);
}
