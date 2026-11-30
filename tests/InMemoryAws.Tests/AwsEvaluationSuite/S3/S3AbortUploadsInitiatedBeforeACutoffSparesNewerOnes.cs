// Translated from behavioral/s3/check_s3_abort_uploads_initiated_before_a_cutoff_spares_newer_ones.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-abort-uploads-initiated-before-a-cutoff-spares-newer-ones</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3AbortUploadsInitiatedBeforeACutoffSparesNewerOnes
{
    /// <summary>Upper bound on any single wait in this check (listing convergence, the server clock passing a second boundary).</summary>
    private const double WaitCapSeconds = 60.0;

    private const string Prefix = "staged/";
    private static readonly (string, string) Gone = ("NoSuchUpload", S3Fidelity.NoSuchUploadMessage);

    /// <summary>
    /// Aborting the uploads ListMultipartUploads shows as initiated before a cutoff ends only those:
    /// the older upload refuses parts, and the newer one still completes with its bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/abort-mpu.html
    /// </summary>
    [Test]
    [DisplayName("s3.s3-abort-uploads-initiated-before-a-cutoff-spares-newer-ones")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mpcut-");

        var older = (await s3.InitiateMultipartUploadAsync(bucket, $"{Prefix}older")).UploadId;
        await s3.UploadPartAsync(new UploadPartRequest { BucketName = bucket, Key = $"{Prefix}older", UploadId = older, PartNumber = 1, InputStream = new MemoryStream(S3Fidelity.Repeat('o', 64)) });
        var olderAt = (await Listed(ctx, s3, bucket, [older]))[older].Initiated;

        await ServerTimeAfter(ctx, bucket, olderAt);
        var newer = (await s3.InitiateMultipartUploadAsync(bucket, $"{Prefix}newer")).UploadId;
        var listing = await Listed(ctx, s3, bucket, [older, newer]);
        var cutoff = listing[newer].Initiated;
        Ensure(
            listing[older].Initiated < cutoff,
            $"the older upload's Initiated {Iso(listing[older].Initiated)} is not before the newer one's {Iso(cutoff)}");

        var stale = listing.Where(u => u.Value.Initiated < cutoff).ToDictionary(u => u.Key, u => u.Value.Key);
        Ensure(
            stale.Count == 1 && stale.GetValueOrDefault(older) == $"{Prefix}older",
            $"uploads initiated before the cutoff: {Py.Repr(stale)}");
        foreach (var (uid, key) in stale)
        {
            await s3.AbortMultipartUploadAsync(bucket, key, uid);
        }

        var remaining = await Listed(ctx, s3, bucket, [newer]);
        Ensure(remaining[newer].Key == $"{Prefix}newer", $"the surviving upload is {Py.Repr(remaining.ToDictionary(r => r.Key, r => r.Value.Key))}");

        var got = await S3Fidelity.ErrorPair(
            () => s3.UploadPartAsync(new UploadPartRequest { BucketName = bucket, Key = $"{Prefix}older", UploadId = older, PartNumber = 2, InputStream = new MemoryStream("o"u8.ToArray()) }),
            "the call succeeded but the upload was aborted");
        Ensure(got == Gone, $"a part sent to the aborted upload answered {Py.Repr(got)}");
        got = await S3Fidelity.ErrorPair(
            () => s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = $"{Prefix}older", UploadId = older }),
            "the call succeeded but the upload was aborted");
        Ensure(got == Gone, $"listing parts of the aborted upload answered {Py.Repr(got)}");

        var body = S3Fidelity.Repeat('n', 128);
        var etag = (await s3.UploadPartAsync(new UploadPartRequest { BucketName = bucket, Key = $"{Prefix}newer", UploadId = newer, PartNumber = 1, InputStream = new MemoryStream(body) })).ETag;
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = $"{Prefix}newer", UploadId = newer, PartETags = [S3Fidelity.Part(1, etag)] });
        using (var read = await s3.GetObjectAsync(bucket, $"{Prefix}newer"))
        {
            var data = await S3Fidelity.ReadBody(read);
            Ensure(data.AsSpan().SequenceEqual(body), $"the completed newer upload reads back {data.Length} bytes, not {body.Length}");
        }

        var keys = ((await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = Prefix })).S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(keys is [$"{Prefix}newer"], $"objects under the staging prefix: {Py.Repr(keys)}");
    }

    private static double Cap(FidelityContext ctx) => Math.Min(WaitCapSeconds, Math.Max(5.0, ctx.TimeLeftSeconds - 60.0));

    private static string Iso(DateTime value) => S3Fidelity.Utc(value).ToString("o", CultureInfo.InvariantCulture);

    /// <summary><c>_open_uploads</c>: UploadId -> (Key, Initiated) for every open upload under the staging prefix.</summary>
    private static async Task<Dictionary<string, (string Key, DateTime Initiated)>> OpenUploads(IAmazonS3 s3, string bucket)
    {
        var found = new Dictionary<string, (string, DateTime)>(StringComparer.Ordinal);
        string? keyMarker = null;
        string? uploadIdMarker = null;
        while (true)
        {
            var page = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Prefix = Prefix, KeyMarker = keyMarker, UploadIdMarker = uploadIdMarker });
            foreach (var up in page.MultipartUploads ?? [])
            {
                found[up.UploadId] = (up.Key, S3Fidelity.Utc(up.Initiated));
            }

            if (page.IsTruncated != true)
            {
                return found;
            }

            keyMarker = page.NextKeyMarker;
            uploadIdMarker = page.NextUploadIdMarker;
        }
    }

    /// <summary><c>_listed</c>: polls the listing until its upload ids are exactly <paramref name="wantIds"/>.</summary>
    private static async Task<Dictionary<string, (string Key, DateTime Initiated)>> Listed(FidelityContext ctx, IAmazonS3 s3, string bucket, string[] wantIds)
    {
        var budget = Cap(ctx);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var seen = await OpenUploads(s3, bucket);
            if (seen.Keys.ToHashSet().SetEquals(wantIds))
            {
                return seen;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"listed upload ids {Py.Repr(seen.Keys.Order(StringComparer.Ordinal).ToList())} never became {Py.Repr(wantIds.Order(StringComparer.Ordinal).ToList())}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0), ctx.CancellationToken);
        }
    }

    /// <summary><c>_server_time_after</c>: waits until S3's own Date header is later than <paramref name="instant"/>, so the next upload starts after it.</summary>
    private static async Task ServerTimeAfter(FidelityContext ctx, string bucket, DateTime instant)
    {
        var budget = Cap(ctx);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var date = await S3Fidelity.ServerNow(ctx, ctx.Region, bucket);
            if (date > instant)
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"the server Date {Iso(date)} never passed {Iso(instant)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(0.5), ctx.CancellationToken);
        }
    }
}
