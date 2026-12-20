// Translated from behavioral/s3/check_slash_only_object_keys_round_trip_in_path_style_without_touching_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.slash-only-object-keys-round-trip-in-path-style-without-touching-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class SlashOnlyObjectKeysRoundTripInPathStyleWithoutTouchingBucket
{
    private const string Check = "slash-only-object-keys-round-trip-in-path-style-without-touching-bucket";

    private static readonly (string?, string?) Missing = ("NoSuchKey", "The specified key does not exist.");

    /// <summary>
    /// The object keys '/' and '//' (paths /&lt;bucket&gt;// and /&lt;bucket&gt;///) are ordinary keys: absent,
    /// then written, listed, read byte-exact and deleted, and the bucket itself is never deleted.
    /// </summary>
    [Test]
    [DisplayName("s3.slash-only-object-keys-round-trip-in-path-style-without-touching-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // _path_client(ctx) with _record_paths: the .NET SDK drops a key's leading slash from the
        // request path (key '/' goes to /<bucket>/), so the object requests are sent signed and raw, to
        // /<bucket>/<key> as botocore sends them, and the path of each is recorded as it is sent.
        var paths = new List<(string Op, string Path)>();
        var s3 = ctx.S3Client(pathStyle: true);
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-slashkey-", client: s3);
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var initial = await Listing(s3, bucket);
        Ensure(initial.Count == 0, $"a new bucket lists {ListingRepr(initial)}");

        async Task<(int Status, Dictionary<string, string> Headers, byte[] Body)> Send(string op, string method, string key, byte[]? body = null)
        {
            var host = $"s3.{ctx.Region}.amazonaws.com";
            var path = $"/{bucket}/{key}";
            var headers = S3Fidelity.SignHeaders(ctx.Region, method, host, path, body ?? [], FidelityTime.UtcNow.UtcDateTime);
            if (body is not null)
            {
                headers["content-type"] = "binary/octet-stream";
            }

            var url = $"https://{host}{S3Fidelity.Quote(path, "/~")}";
            paths.Add((op, new Uri(url).AbsolutePath));
            return await S3Fidelity.Send(ctx, method, url, headers, body);
        }

        async Task<(int Status, string? Code, string? Message)> Refusal(string op, string method, string key)
        {
            var (status, _, body) = await Send(op, method, key);
            Ensure(status >= 300, $"expected the call to be refused, but it succeeded: HTTP {status}");
            if (body.Length == 0)
            {
                // botocore's code and message for a refusal with no body: the status and its reason phrase.
                return (status, status.ToString(System.Globalization.CultureInfo.InvariantCulture), S3Fidelity.ReasonPhrase(status));
            }

            var (code, message) = S3Fidelity.XmlCodeMessage(body);
            return (status, code, message);
        }

        async Task RoundTrip(string key, byte[] body)
        {
            var wantPath = $"/{bucket}/{key}";
            paths.Clear();
            var got = await Refusal("HeadObject", "HEAD", key);
            Ensure(got == (404, "404", "Not Found"), $"HeadObject of absent key {Py.Repr(key)} gave {Repr(got)}");
            got = await Refusal("GetObject", "GET", key);
            Ensure(got == (404, Missing.Item1, Missing.Item2), $"GetObject of absent key {Py.Repr(key)} gave {Repr(got)}");

            var put = await Send("PutObject", "PUT", key, body);
            Ensure(put.Status == 200, $"PutObject of key {Py.Repr(key)} answered {put.Status}");
#pragma warning disable CA5351 // The check's ETag, not security.
            var md5 = $"\"{Convert.ToHexStringLower(MD5.HashData(body))}\"";
#pragma warning restore CA5351
            var putEtag = put.Headers.GetValueOrDefault("etag");
            Ensure(putEtag == md5, $"PutObject of key {Py.Repr(key)} returned ETag {Py.Repr(putEtag)}, not {md5}");
            var listed = await Listing(s3, bucket);
            Ensure(listed.SequenceEqual([(key, (long)body.Length)]), $"after writing key {Py.Repr(key)} the bucket lists {ListingRepr(listed)}");

            var gotObj = await Send("GetObject", "GET", key);
            Ensure(gotObj.Status == 200, $"GetObject of key {Py.Repr(key)} answered {gotObj.Status}");
            Ensure(gotObj.Body.SequenceEqual(body), $"GetObject of key {Py.Repr(key)} returned {Py.Repr(gotObj.Body)}, expected {Py.Repr(body)}");
            var getEtag = gotObj.Headers.GetValueOrDefault("etag");
            Ensure(getEtag == md5, $"GetObject of key {Py.Repr(key)} returned ETag {Py.Repr(getEtag)}");

            var resp = await Send("DeleteObject", "DELETE", key);
            Ensure(resp.Status == 204, $"DeleteObject of key {Py.Repr(key)} answered HTTP {resp.Status}, expected 204");
            got = await Refusal("GetObject", "GET", key);
            Ensure(got == (404, Missing.Item1, Missing.Item2), $"GetObject of deleted key {Py.Repr(key)} gave {Repr(got)}");
            var after = await Listing(s3, bucket);
            Ensure(after.Count == 0, $"after deleting {Py.Repr(key)} the bucket lists {ListingRepr(after)}");
            var hb = await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket });
            Ensure((int)hb.HttpStatusCode == 200, $"HeadBucket after deleting key {Py.Repr(key)} answered {(int)hb.HttpStatusCode}");

            string[] objectOps = ["HeadObject", "GetObject", "PutObject", "DeleteObject"];
            var sent = paths.Where(p => objectOps.Contains(p.Op)).ToList();
            var wrong = sent.Where(p => p.Path != wantPath).ToList();
            Ensure(wrong.Count == 0, $"object requests for key {Py.Repr(key)} went to {PathsRepr(sent)}; each must be sent to {Py.Repr(wantPath)}");
            var unsent = objectOps.Except(sent.Select(p => p.Op)).Order(StringComparer.Ordinal).ToList();
            Ensure(unsent.Count == 0, $"no request was recorded for {Py.Repr(unsent)} on key {Py.Repr(key)}");
        }

        await RoundTrip("/", "single slash key payload\n"u8.ToArray());
        await RoundTrip("//", "double slash key payload, longer\n"u8.ToArray());
    }

    /// <summary><c>_listing(s3, bucket)</c>: (Key, Size) of every object, across pages.</summary>
    private static async Task<List<(string Key, long Size)>> Listing(IAmazonS3 s3, string bucket)
    {
        var found = new List<(string, long)>();
        var request = new ListObjectsV2Request { BucketName = bucket };
        while (true)
        {
            var page = await s3.ListObjectsV2Async(request);
            found.AddRange((page.S3Objects ?? []).Select(o => (o.Key, o.Size ?? 0)));
            if (page.IsTruncated != true)
            {
                return found;
            }

            request.ContinuationToken = page.NextContinuationToken;
        }
    }

    private static string ListingRepr(List<(string Key, long Size)> listing) =>
        "[" + string.Join(", ", listing.Select(e => $"({Py.Repr(e.Key)}, {e.Size})")) + "]";

    private static string Repr((int Status, string? Code, string? Message) refusal) =>
        $"({refusal.Status}, {Py.Repr(refusal.Code)}, {Py.Repr(refusal.Message)})";

    private static string PathsRepr(List<(string Op, string Path)> paths) =>
        "[" + string.Join(", ", paths.Select(e => $"({Py.Repr(e.Op)}, {Py.Repr(e.Path)})")) + "]";
}
