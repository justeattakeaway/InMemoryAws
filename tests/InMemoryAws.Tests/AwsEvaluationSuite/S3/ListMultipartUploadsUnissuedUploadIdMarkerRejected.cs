// Translated from behavioral/s3/check_list_multipart_uploads_unissued_upload_id_marker_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-multipart-uploads-unissued-upload-id-marker-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListMultipartUploadsUnissuedUploadIdMarkerRejected
{
    private const string Check = "list-multipart-uploads-unissued-upload-id-marker-rejected";
    private const string Forged = "made-up-marker-value";
    private static readonly string[] Keys = ["ledger/one.dat", "ledger/two.dat", "ledger/zed.dat"];

    /// <summary>
    /// ListMultipartUploads refuses an upload-id-marker that no upload in the bucket carries, and
    /// the in-progress uploads are unchanged; the marker S3 issued still resumes after its upload.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_ListMultipartUploads.html
    /// </summary>
    [Test]
    [DisplayName("s3.list-multipart-uploads-unissued-upload-id-marker-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mpumark-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in Keys)
        {
            ids[key] = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        }

        var want = Keys.Select(k => (k, ids[k])).ToList();
        var before = await AwaitListing(s3, bucket, want);
        Ensure(before.SequenceEqual(want), $"the uploads listed as {Py.Repr(before)}, expected {Py.Repr(want)}");
        var middle = Keys[1];
        var resumed = await Pairs(s3, new ListMultipartUploadsRequest { BucketName = bucket, KeyMarker = middle, UploadIdMarker = ids[middle] });
        Ensure(resumed.SequenceEqual(want.Skip(2)), $"the issued marker pair for {Py.Repr(middle)} must resume at the next key; got {Py.Repr(resumed)}");

        var error = await S3Fidelity.Error(
            () => s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, KeyMarker = middle, UploadIdMarker = Forged }),
            "the listing was accepted");
        var refused = (error.Code, (int)error.StatusCode, error.Message);
        Ensure(
            refused == ("InvalidArgument", 400, "Invalid uploadId marker"),
            $"an upload-id-marker no upload carries returned ({Py.Repr(refused.Code)}, {refused.Item2}, {Py.Repr(refused.Message)})");
        var after = await Pairs(s3, new ListMultipartUploadsRequest { BucketName = bucket });
        Ensure(after.SequenceEqual(want), $"after the refusal the uploads listed as {Py.Repr(after)}, expected {Py.Repr(want)}");
    }

    /// <summary><c>_pairs(resp)</c>: (Key, UploadId) of each listed upload, in the order the response gave them.</summary>
    private static async Task<List<(string Key, string UploadId)>> Pairs(IAmazonS3 s3, ListMultipartUploadsRequest request) =>
        [.. ((await s3.ListMultipartUploadsAsync(request)).MultipartUploads ?? []).Select(u => (u.Key, u.UploadId))];

    /// <summary><c>_await_listing</c>: the upload listing, polled until it holds <paramref name="want"/>.</summary>
    private static async Task<List<(string Key, string UploadId)>> AwaitListing(IAmazonS3 s3, string bucket, List<(string Key, string UploadId)> want, double budgetS = 30.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = await Pairs(s3, new ListMultipartUploadsRequest { BucketName = bucket });
            if (got.SequenceEqual(want))
            {
                return got;
            }

            Ensure(clock.Elapsed.TotalSeconds <= budgetS, $"after {budgetS}s the uploads listed as {Py.Repr(got)}, not {Py.Repr(want)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
