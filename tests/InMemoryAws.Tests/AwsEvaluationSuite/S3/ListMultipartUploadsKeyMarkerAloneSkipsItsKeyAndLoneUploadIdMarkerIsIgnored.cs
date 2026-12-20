// Translated from behavioral/s3/check_list_multipart_uploads_key_marker_alone_skips_its_key_and_lone_upload_id_marker_is_ignored.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-multipart-uploads-key-marker-alone-skips-its-key-and-lone-upload-id-marker-is-ignored</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListMultipartUploadsKeyMarkerAloneSkipsItsKeyAndLoneUploadIdMarkerIsIgnored
{
    private const string Check = "list-multipart-uploads-key-marker-alone-skips-its-key-and-lone-upload-id-marker-is-ignored";

    /// <summary>The middle key carries two uploads, so a key-marker naming it must drop both.</summary>
    private static readonly string[] Plan = ["batch/alpha.bin", "batch/kilo.bin", "batch/kilo.bin", "batch/tango.bin"];

    /// <summary>
    /// A key-marker without an upload-id-marker lists only keys after it, dropping every upload of
    /// the marker's own key; an upload-id-marker without a key-marker is ignored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_ListMultipartUploads.html
    /// </summary>
    [Test]
    [DisplayName("s3.list-multipart-uploads-key-marker-alone-skips-its-key-and-lone-upload-id-marker-is-ignored")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mpukey-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var made = new List<(string Key, string UploadId)>();
        foreach (var key in Plan)
        {
            var upload = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
            made.Add((key, upload));
        }

        var everything = Sorted(made);
        string alpha = Plan[0], kilo = Plan[1], tango = Plan[3];
        var full = await AwaitListing(s3, bucket, everything);
        Ensure(Sorted(full).SequenceEqual(everything), $"the bucket listed {Py.Repr(full)}, expected {Py.Repr(everything)}");
        var fullKeys = full.Select(p => p.Key).ToList();
        Ensure(fullKeys.SequenceEqual(Plan.Order(StringComparer.Ordinal)), $"uploads must list in ascending key order; got keys {Py.Repr(fullKeys)}");

        var afterKilo = await Pairs(s3, new ListMultipartUploadsRequest { BucketName = bucket, KeyMarker = kilo });
        Ensure(
            afterKilo.SequenceEqual(made.Where(p => p.Key == tango)),
            $"key-marker {Py.Repr(kilo)} alone must list only {Py.Repr(tango)}, dropping both {Py.Repr(kilo)} uploads; got {Py.Repr(afterKilo)}");
        var between = await Pairs(s3, new ListMultipartUploadsRequest { BucketName = bucket, KeyMarker = "batch/bravo.bin" });
        Ensure(
            Sorted(between).SequenceEqual(everything.Where(p => p.Key != alpha)),
            $"a key-marker naming no upload must resume at the next key after it; got {Py.Repr(between)}");
        var tangoId = made.First(p => p.Key == tango).UploadId;
        var lone = await Pairs(s3, new ListMultipartUploadsRequest { BucketName = bucket, UploadIdMarker = tangoId });
        Ensure(
            Sorted(lone).SequenceEqual(everything),
            $"an upload-id-marker without a key-marker must be ignored and list all {everything.Count} uploads; got {Py.Repr(lone)}");
    }

    /// <summary><c>_pairs(resp)</c>: (Key, UploadId) of each listed upload, in the order the response gave them.</summary>
    private static async Task<List<(string Key, string UploadId)>> Pairs(IAmazonS3 s3, ListMultipartUploadsRequest request)
    {
        var resp = await s3.ListMultipartUploadsAsync(request);
        Ensure(resp.IsTruncated == false, $"a listing of four uploads was truncated: {Py.Repr(resp.IsTruncated)}");
        return [.. (resp.MultipartUploads ?? []).Select(u => (u.Key, u.UploadId))];
    }

    /// <summary><c>_await_listing</c>: the upload listing, polled until it holds <paramref name="want"/>.</summary>
    private static async Task<List<(string Key, string UploadId)>> AwaitListing(IAmazonS3 s3, string bucket, List<(string Key, string UploadId)> want, double budgetS = 30.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = await Pairs(s3, new ListMultipartUploadsRequest { BucketName = bucket });
            if (Sorted(got).SequenceEqual(want))
            {
                return got;
            }

            Ensure(clock.Elapsed.TotalSeconds <= budgetS, $"after {budgetS}s the uploads listed as {Py.Repr(got)}, not {Py.Repr(want)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    private static List<(string Key, string UploadId)> Sorted(IEnumerable<(string Key, string UploadId)> pairs) =>
        [.. pairs.OrderBy(p => p.Key, StringComparer.Ordinal).ThenBy(p => p.UploadId, StringComparer.Ordinal)];
}
