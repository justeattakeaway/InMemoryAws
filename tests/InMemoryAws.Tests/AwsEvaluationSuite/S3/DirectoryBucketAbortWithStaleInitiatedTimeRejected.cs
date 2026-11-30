// Translated from behavioral/s3/check_directory_bucket_abort_with_stale_initiated_time_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-abort-with-stale-initiated-time-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketAbortWithStaleInitiatedTimeRejected
{
    /// <summary>S3 Express One Zone zone IDs per Region; zone IDs are the same physical zones in every account.</summary>
    private static readonly Dictionary<string, string[]> ZonesByRegion = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
    };

    private const string PreconditionMsg = "At least one of the pre-conditions you specified did not hold";

    /// <summary>
    /// On a directory bucket, AbortMultipartUpload with an IfMatchInitiatedTime other than the
    /// upload's own is refused with 412 and leaves the upload and its parts; the matching time aborts.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-abort-with-stale-initiated-time-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var control = ctx.S3Control;
        var data = ctx.S3;
        Ensure(ZonesByRegion.TryGetValue(ctx.Region, out var zones), $"region {Py.Repr(ctx.Region)} has no S3 Express One Zone zone IDs in this table");
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, control, FidelityContext.UniqueName("sim2real-dbinit-"), zones);

        const string folder = "drafts/";
        const string key = folder + "sheet.csv";
        var uploadId = (await data.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(data, bucket, key, uploadId));
        var part = S3Fidelity.RepeatText("col_a,col_b\n", 200);
        await S3Fidelity.UploadPartETag(data, bucket, key, uploadId, 1, part);

        // A directory bucket accepts only a listing prefix that ends in the delimiter.
        var started = (await S3Fidelity.OpenUploads(data, bucket, folder)).GetValueOrDefault(uploadId);
        Ensure(started is not null, $"ListMultipartUploads gave Initiated {Py.Repr(started)} for the open upload, expected a timestamp");
        var stale = started.Value - TimeSpan.FromHours(1);

        var got = await S3Fidelity.ErrorWithStatus(
            () => data.AbortMultipartUploadAsync(new AbortMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, IfMatchInitiatedTime = stale }),
            "the call was expected to be refused but succeeded");
        Ensure(
            (got.Status, got.Code, got.Message) == (412, "PreconditionFailed", PreconditionMsg),
            $"abort with an initiated time one hour early gave ({got.Status}, {Py.Repr(got.Code)}, {Py.Repr(got.Message)})");

        Ensure(
            (await S3Fidelity.OpenUploads(data, bucket, folder)).GetValueOrDefault(uploadId) == started,
            "the refused abort removed the upload or changed its Initiated time");
        var sizes = ((await data.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId })).Parts ?? []).Select(p => p.Size).ToList();
        Ensure(sizes.SequenceEqual([(long?)part.Length]), $"the refused abort changed the upload's parts: sizes {Py.Repr(sizes)}");

        var done = await data.AbortMultipartUploadAsync(new AbortMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, IfMatchInitiatedTime = started });
        var status = (int)done.HttpStatusCode;
        Ensure(status == 204, $"abort with the upload's own initiated time answered HTTP {status}");
        Ensure(
            !(await S3Fidelity.OpenUploads(data, bucket, folder)).ContainsKey(uploadId),
            "the upload is still listed after the abort whose initiated time matched");

        var again = await data.AbortMultipartUploadAsync(new AbortMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, IfMatchInitiatedTime = stale });
        status = (int)again.HttpStatusCode;
        Ensure(status == 204, $"a conditional abort of an upload that no longer exists answered HTTP {status}, expected 204");
    }
}
