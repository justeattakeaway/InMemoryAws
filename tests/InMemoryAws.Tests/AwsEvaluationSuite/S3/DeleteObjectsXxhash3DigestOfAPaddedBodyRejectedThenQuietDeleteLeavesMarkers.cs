// Translated from behavioral/s3/check_delete_objects_xxhash3_digest_of_a_padded_body_rejected_then_quiet_delete_leaves_markers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.IO.Hashing;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-xxhash3-digest-of-a-padded-body-rejected-then-quiet-delete-leaves-markers</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class DeleteObjectsXxhash3DigestOfAPaddedBodyRejectedThenQuietDeleteLeavesMarkers
{
    private const string Check = "delete-objects-xxhash3-digest-of-a-padded-body-rejected-then-quiet-delete-leaves-markers";
    private const string Header = "x-amz-checksum-xxhash3";

    private static readonly SortedDictionary<string, byte[]> Ledger = new(StringComparer.Ordinal)
    {
        ["ledger/2031-q1.csv"] = "region,total\nnorth,17\n"u8.ToArray(),
        ["ledger/2031-q2.csv"] = "region,total\nsouth,42\n"u8.ToArray(),
    };

    [GeneratedRegex("^[A-Za-z0-9._-]{16,}$")]
    private static partial Regex VersionId();

    /// <summary>Base64 of the 64-bit XXH3 digest of the data.</summary>
    private static string Xxh3B64(byte[] data) => Convert.ToBase64String(XxHash3.Hash(data));

    /// <summary>The version id when it is a generated S3 version id; <paramref name="what"/> names where it came from.</summary>
    private static string Shaped(string? vid, string what)
    {
        Ensure(vid is not null && vid != "null" && VersionId().IsMatch(vid), $"{what} carried VersionId {Py.Repr(vid)}, expected a generated version id");
        return vid;
    }

    /// <summary><c>({key: [(version, latest)]}, {key: [(marker, latest)]})</c> under the ledger prefix.</summary>
    private static async Task<(SortedDictionary<string, List<(string, bool)>> Versions, SortedDictionary<string, List<(string, bool)>> Markers)> Versions(IAmazonS3 s3, string bucket)
    {
        var versions = new SortedDictionary<string, List<(string, bool)>>(StringComparer.Ordinal);
        var markers = new SortedDictionary<string, List<(string, bool)>>(StringComparer.Ordinal);
        foreach (var v in (await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = "ledger/" })).Versions ?? [])
        {
            var into = v.IsDeleteMarker == true ? markers : versions;
            if (!into.TryGetValue(v.Key, out var list))
            {
                into[v.Key] = list = [];
            }

            list.Add((v.VersionId, v.IsLatest == true));
        }

        return (versions, markers);
    }

    private static string Repr(SortedDictionary<string, List<(string Id, bool Latest)>> map) =>
        "{" + string.Join(", ", map.Select(e => $"{Py.Repr(e.Key)}: [{string.Join(", ", e.Value.Select(v => $"({Py.Repr(v.Id)}, {(v.Latest ? "True" : "False")})"))}]")) + "}";

    private static string Repr((string? Code, string? Message, int Status) r) => $"({r.Status}, {Py.Repr(r.Code)}, {Py.Repr(r.Message)})";

    /// <summary>
    /// DeleteObjects whose XXHASH3 header is the digest of its body plus one byte is refused BadDigest
    /// and lays no delete marker; with the body's true XXH3 a quiet delete answers no entries and leaves
    /// a latest delete marker on each key while the earlier versions stay readable.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-xxhash3-digest-of-a-padded-body-rejected-then-quiet-delete-leaves-markers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var pad = false;
        (string? Digest, byte[] Body)? sent = null;
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (!S3Fidelity.IsDeleteObjects(request))
            {
                return;
            }

            // ChecksumAlgorithm=XXHASH3: the digest of the body, as botocore computes it.
            S3Fidelity.StampChecksum(request, "XXHASH3");

            if (pad)
            {
                // The header carries the XXH3 of the exact body with one extra byte, so only the body differs.
                S3Fidelity.SetRequestHeader(request, Header, Xxh3B64([.. S3Fidelity.RequestBody(request), (byte)'\n']));
            }

            sent = (S3Fidelity.RequestHeader(request, Header), S3Fidelity.RequestBody(request));
        });
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dx3-", client: s3);
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);
        var written = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, body) in Ledger)
        {
            written[key] = Shaped((await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) })).VersionId, $"PutObject {Py.Repr(key)}");
        }

        Task<DeleteObjectsResponse> Delete() => s3.DeleteObjectsAsync(new DeleteObjectsRequest
        {
            BucketName = bucket,
            Objects = [.. Ledger.Keys.Select(k => new KeyVersion { Key = k })],
            Quiet = true,
        });

        pad = true;
        (string? Code, string? Message, int Status) got;
        try
        {
            got = await S3Fidelity.RefusalWithStatus(Delete, "the request was expected to be refused, yet it returned a response");
        }
        finally
        {
            pad = false;
        }

        var want = ((string?)"BadDigest", (string?)"The XXHASH3 you specified did not match the calculated checksum.", 400);
        Ensure(got == want, $"DeleteObjects with a padded-body XXHASH3 was answered {Repr(got)}, expected {Repr(want)}");
        var (versions, markers) = await Versions(s3, bucket);
        Ensure(markers.Count == 0, $"the refused DeleteObjects still laid delete markers: {Repr(markers)}");
        Ensure(
            versions.Count == written.Count && written.All(w => versions.TryGetValue(w.Key, out var l) && l.SequenceEqual([(w.Value, true)])),
            $"after the refusal the versions were {Repr(versions)}, expected each written version latest");

        sent = null;
        var done = await Delete();
        Ensure(sent is not null, "the accepted DeleteObjects was not captured before sending");
        var digest = sent.Value.Digest;
        Ensure(digest == Xxh3B64(sent.Value.Body), $"the accepted request carried XXHASH3 {Py.Repr(digest)}, not the digest of the body it sent");
        Ensure(
            (done.DeletedObjects ?? []).Count == 0 && (done.DeleteErrors ?? []).Count == 0,
            $"a quiet DeleteObjects answered entries: Deleted {Py.Repr(S3Fidelity.DeletedKeys(done))}, Errors {S3Fidelity.DeleteErrorsRepr(done)}");
        (versions, markers) = await Versions(s3, bucket);
        Ensure(markers.Keys.SequenceEqual(Ledger.Keys), $"delete markers landed on {Py.Repr(markers.Keys.ToList())}");
        Ensure(markers.Values.All(m => m.Count == 1 && m[0].Item2), $"each key should hold one latest delete marker, got {Repr(markers)}");
        foreach (var (key, held) in markers)
        {
            Shaped(held[0].Item1, $"the delete marker on {Py.Repr(key)}");
        }

        Ensure(
            versions.Count == written.Count && written.All(w => versions.TryGetValue(w.Key, out var l) && l.SequenceEqual([(w.Value, false)])),
            $"the written versions should survive as non-latest, got {Repr(versions)}");
        foreach (var (key, body) in Ledger)
        {
            var error = await S3Fidelity.Error(() => s3.GetObjectMetadataAsync(bucket, key), "the request was expected to be refused, yet it returned a response");
            var (headCode, headMessage) = S3Fidelity.HeadError(error);
            Ensure(((int)error.StatusCode, headCode, headMessage) == (404, "404", "Not Found"), $"HeadObject on deleted {Py.Repr(key)} answered ({(int)error.StatusCode}, {Py.Repr(headCode)}, {Py.Repr(headMessage)})");
            using var kept = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = written[key] });
            var keptBody = await S3Fidelity.ReadBody(kept);
            Ensure(keptBody.SequenceEqual(body), $"the earlier version of {Py.Repr(key)} read back {Py.Repr(keptBody)}, wrote {Py.Repr(body)}");
        }
    }
}
