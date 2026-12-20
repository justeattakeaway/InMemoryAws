// Translated from behavioral/s3/check_delete_objects_xxhash64_header_holding_an_xxh3_digest_rejected_then_version_delete_reverts_latest.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.IO.Hashing;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-xxhash64-header-holding-an-xxh3-digest-rejected-then-version-delete-reverts-latest</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class DeleteObjectsXxhash64HeaderHoldingAnXxh3DigestRejectedThenVersionDeleteRevertsLatest
{
    private const string Check = "delete-objects-xxhash64-header-holding-an-xxh3-digest-rejected-then-version-delete-reverts-latest";
    private const string Key = "config/settings.json";
    private const string Header = "x-amz-checksum-xxhash64";

    private static readonly byte[] First = "{\"mode\": \"stable\", \"rev\": 1}"u8.ToArray();
    private static readonly byte[] Second = "{\"mode\": \"canary\", \"rev\": 2}"u8.ToArray();

    [GeneratedRegex("^[A-Za-z0-9._-]{16,}$")]
    private static partial Regex VersionIdShape();

    private static string Xxh64(byte[] data) => Convert.ToBase64String(XxHash64.Hash(data));

    private static string Xxh3(byte[] data) => Convert.ToBase64String(XxHash3.Hash(data));

    /// <summary>The <c>VersionId</c> a write to a versioning-enabled bucket answered, checked for its shape.</summary>
    private static string VersionId(PutObjectResponse output)
    {
        var vid = output.VersionId;
        Ensure(
            vid is not null && vid != "null" && VersionIdShape().IsMatch(vid),
            $"a write to a versioning-enabled bucket answered VersionId {Py.Repr(vid)}, expected a generated version id");
        return vid;
    }

    /// <summary><c>(versions, markers)</c> of the key as <c>(VersionId, IsLatest)</c> pairs, sorted.</summary>
    private static async Task<(List<(string, bool)> Versions, List<(string, bool)> Markers)> History(IAmazonS3 s3, string bucket)
    {
        var all = ((await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = Key })).Versions ?? []).Where(v => v.Key == Key).ToList();
        List<(string, bool)> Pairs(bool markers) =>
            [.. all.Where(v => (v.IsDeleteMarker == true) == markers).Select(v => (v.VersionId, v.IsLatest == true)).OrderBy(p => p.VersionId, StringComparer.Ordinal).ThenBy(p => p.Item2)];
        return (Pairs(false), Pairs(true));
    }

    private static string Repr((List<(string Id, bool Latest)> Versions, List<(string Id, bool Latest)> Markers) h)
    {
        static string List(List<(string Id, bool Latest)> l) => "[" + string.Join(", ", l.Select(v => $"({Py.Repr(v.Id)}, {(v.Latest ? "True" : "False")})")) + "]";
        return $"({List(h.Versions)}, {List(h.Markers)})";
    }

    private static string Repr((string? Code, string? Message, int Status) r) => $"({r.Status}, {Py.Repr(r.Code)}, {Py.Repr(r.Message)})";

    /// <summary>
    /// A DeleteObjects XXHASH64 header holding the body's XXH3 digest is refused BadDigest; with the true
    /// XXH64 a delete naming the current VersionId removes it for good, so the older version is latest again.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-xxhash64-header-holding-an-xxh3-digest-rejected-then-version-delete-reverts-latest")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var otherAlgorithm = false;
        (string? Digest, byte[] Body)? sent = null;
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (!S3Fidelity.IsDeleteObjects(request))
            {
                return;
            }

            // ChecksumAlgorithm=XXHASH64: the digest of the body, as botocore computes it.
            S3Fidelity.StampChecksum(request, "XXHASH64");

            if (otherAlgorithm)
            {
                // Same 8-byte width as XXH64, computed with XXH3 over the very body sent.
                S3Fidelity.SetRequestHeader(request, Header, Xxh3(S3Fidelity.RequestBody(request)));
            }

            sent = (S3Fidelity.RequestHeader(request, Header), S3Fidelity.RequestBody(request));
        });
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dx64-", client: s3);
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);
        var old = VersionId(await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(First) }));
        var @new = VersionId(await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(Second) }));
        Ensure(old != @new, "two writes to a versioned key answered the same VersionId");

        Task<DeleteObjectsResponse> Delete() => s3.DeleteObjectsAsync(new DeleteObjectsRequest
        {
            BucketName = bucket,
            Objects = [new KeyVersion { Key = Key, VersionId = @new }],
        });

        otherAlgorithm = true;
        (string? Code, string? Message, int Status) got;
        try
        {
            got = await S3Fidelity.RefusalWithStatus(Delete, "the call was meant to be refused but answered");
        }
        finally
        {
            otherAlgorithm = false;
        }

        var want = ((string?)"BadDigest", (string?)"The XXHASH64 you specified did not match the calculated checksum.", 400);
        Ensure(got == want, $"an XXH3 digest under the XXHASH64 header was answered {Repr(got)}, expected {Repr(want)}");
        var history = await History(s3, bucket);
        List<(string, bool)> wantVersions = [.. new[] { (old, false), (@new, true) }.OrderBy(p => p.Item1, StringComparer.Ordinal).ThenBy(p => p.Item2)];
        Ensure(history.Versions.SequenceEqual(wantVersions) && history.Markers.Count == 0, $"after the refusal the key's history was {Repr(history)}");

        sent = null;
        var done = await Delete();
        Ensure(sent is not null, "the accepted DeleteObjects was not captured before sending");
        var digest = sent.Value.Digest;
        Ensure(digest == Xxh64(sent.Value.Body), $"the accepted request carried XXHASH64 {Py.Repr(digest)}, not its body's XXH64");
        var entries = (done.DeletedObjects ?? []).Select(d => (d.Key, d.VersionId, d.DeleteMarker)).ToList();
        Ensure(
            entries.Count == 1 && entries[0] == (Key, @new, (bool?)null),
            $"the version delete reported {Py.Repr(entries.Select(e => $"({e.Key}, {e.VersionId}, {e.DeleteMarker})").ToList())}, expected one entry for the deleted version, no marker");
        Ensure((done.DeleteErrors ?? []).Count == 0, $"the version delete reported Errors {S3Fidelity.DeleteErrorsRepr(done)}");
        history = await History(s3, bucket);
        Ensure(history.Versions.SequenceEqual([(old, true)]) && history.Markers.Count == 0, $"after the version delete the key's history was {Repr(history)}");

        using (var current = await s3.GetObjectAsync(bucket, Key))
        {
            var body = await S3Fidelity.ReadBody(current);
            Ensure(current.VersionId == old && body.SequenceEqual(First), "the unversioned read should serve the first version again");
        }

        var gone = await S3Fidelity.RefusalWithStatus(
            () => s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = @new }),
            "the call was meant to be refused but answered");
        Ensure(gone == ("NoSuchVersion", "The specified version does not exist.", 404), $"reading the deleted version answered {Repr(gone)}");
    }
}
