// Translated from behavioral/s3/check_directory_bucket_lists_prefix_of_in_progress_multipart_upload.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-lists-prefix-of-in-progress-multipart-upload</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketListsPrefixOfInProgressMultipartUpload
{
    private const string Check = "directory-bucket-lists-prefix-of-in-progress-multipart-upload";

    private const string PendingKey = "uploads-pending/archive.bin";

    private const string DoneKey = "uploads-done/archive.bin";

    /// <summary>
    /// A directory bucket's delimited ListObjectsV2 shows the prefix of an in-progress multipart upload
    /// and drops it once aborted, while a general purpose bucket never lists an upload-only prefix.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-lists-prefix-of-in-progress-multipart-upload")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var zonal = await S3Fidelity.DirectoryBucket(ctx, ctx.S3Control, "sim2real-mpl-");
        var general = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpl-gp-");

        var uploads = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var bucket in new[] { zonal, general })
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = DoneKey, ContentBody = "completed object" });
            var up = await s3.InitiateMultipartUploadAsync(bucket, PendingKey);
            uploads[bucket] = up.UploadId;
            ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, PendingKey, up.UploadId));
            var listed = (await AllUploads(s3, bucket)).Where(u => u.UploadId == up.UploadId).Select(u => u.Key).ToList();
            Ensure(listed.SequenceEqual([PendingKey]), $"ListMultipartUploads showed {Py.Repr(listed)} for the new upload");
        }

        var budget = Math.Max(15.0, Math.Min(60.0, ctx.TimeLeftSeconds / 4));
        var zonalView = await Settle(() => Listing(s3, zonal), ["uploads-done/", "uploads-pending/"], budget);
        Ensure(zonalView.Keys.Count == 0, $"the directory bucket listed keys {Py.Repr(zonalView.Keys)} at the top level");

        var generalView = await Settle(() => Listing(s3, general), ["uploads-done/"], budget);
        Ensure(!generalView.Prefixes.Contains("uploads-pending/"), $"the general purpose bucket listed an upload-only prefix: {Py.Repr(generalView.Prefixes)}");

        var pending = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = zonal, Prefix = "uploads-pending/" });
        Ensure(pending.KeyCount == 0 && (pending.S3Objects ?? []).Count == 0, $"the in-progress upload's key was listed as an object: {Py.Repr(pending.S3Objects?.Select(o => o.Key).ToList())}");

        await s3.AbortMultipartUploadAsync(zonal, PendingKey, uploads[zonal]);
        await Settle(() => Listing(s3, zonal), ["uploads-done/"], budget);
    }

    private static async Task<List<MultipartUpload>> AllUploads(IAmazonS3 s3, string bucket)
    {
        var all = new List<MultipartUpload>();
        string? keyMarker = null;
        string? uploadIdMarker = null;
        while (true)
        {
            var page = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, KeyMarker = keyMarker, UploadIdMarker = uploadIdMarker });
            all.AddRange(page.MultipartUploads ?? []);
            if (page.IsTruncated != true)
            {
                return all;
            }

            (keyMarker, uploadIdMarker) = (page.NextKeyMarker, page.NextUploadIdMarker);
        }
    }

    /// <summary><c>_listing</c>: (common prefixes, keys) of a delimited listing of the whole bucket, every page.</summary>
    private static async Task<(List<string> Prefixes, List<string> Keys)> Listing(IAmazonS3 s3, string bucket)
    {
        var prefixes = new List<string>();
        var keys = new List<string>();
        string? token = null;
        do
        {
            var page = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/", ContinuationToken = token });
            prefixes.AddRange(page.CommonPrefixes ?? []);
            keys.AddRange((page.S3Objects ?? []).Select(o => o.Key));
            token = page.IsTruncated == true ? page.NextContinuationToken : null;
        }
        while (token is not null);

        return ([.. prefixes.Order(StringComparer.Ordinal)], [.. keys.Order(StringComparer.Ordinal)]);
    }

    /// <summary><c>_settle</c>: polls until the listing is (<paramref name="prefixes"/>, no keys).</summary>
    private static async Task<(List<string> Prefixes, List<string> Keys)> Settle(
        Func<Task<(List<string> Prefixes, List<string> Keys)>> read, string[] prefixes, double budgetS)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = await read();
            if (got.Prefixes.SequenceEqual(prefixes) && got.Keys.Count == 0)
            {
                return got;
            }

            if (clock.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"read settled on ({Py.Repr(got.Prefixes)}, {Py.Repr(got.Keys)}), expected ({Py.Repr(prefixes)}, [])");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
