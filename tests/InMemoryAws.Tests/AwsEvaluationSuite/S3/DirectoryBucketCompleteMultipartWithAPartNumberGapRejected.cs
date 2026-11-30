// Translated from behavioral/s3/check_directory_bucket_complete_multipart_with_a_part_number_gap_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-complete-multipart-with-a-part-number-gap-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketCompleteMultipartWithAPartNumberGapRejected
{
    private const string Check = "directory-bucket-complete-multipart-with-a-part-number-gap-rejected";

    /// <summary>Physical zone IDs (identical across accounts) that offer S3 Express One Zone.</summary>
    private static readonly Dictionary<string, string[]> ExpressZones = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
    };

    /// <summary>Every part but the last is at least 5 MiB.</summary>
    private static readonly byte[] Lead = S3Fidelity.Repeat('L', 5 * 1024 * 1024);

    private static readonly byte[] Middle = S3Fidelity.Repeat('M', 5 * 1024 * 1024);

    private static readonly byte[] Last = S3Fidelity.RepeatText("end-of-object;", 40);

    private const string Obj = "gapped/object.bin";

    /// <summary>
    /// A directory bucket completes a multipart upload only from consecutive part numbers starting at 1:
    /// parts 1 and 3 are refused there yet accepted by a general-purpose bucket, and 1, 2, 3 then complete.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-complete-multipart-with-a-part-number-gap-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        var twin = await S3Fidelity.GeneralPurposeBucket(ctx, s3, "sim2real-gap-gp", Check);
        var twinUid = await StartUpload(ctx, s3, twin);
        PartETag[] twinParts = [await Part(s3, twin, twinUid, 1, Lead), await Part(s3, twin, twinUid, 3, Last)];
        await S3Fidelity.Complete(s3, twin, Obj, twinUid, twinParts);
        var twinBody = await S3Fidelity.GetBytes(s3, twin, Obj);
        Ensure(
            twinBody.SequenceEqual([.. Lead, .. Last]),
            $"the general-purpose bucket assembled {twinBody.Length} bytes from parts 1 and 3, expected {Lead.Length + Last.Length}");

        Ensure(ExpressZones.TryGetValue(ctx.Region, out var zones), $"region {Py.Repr(ctx.Region)} has no S3 Express zone IDs in this check");
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, ctx.S3Control, FidelityContext.UniqueName("sim2real-gap"), zones);
        var uid = await StartUpload(ctx, s3, bucket);
        var one = await Part(s3, bucket, uid, 1, Lead);
        var three = await Part(s3, bucket, uid, 3, Last);

        var got = await S3Fidelity.ClientError(() => S3Fidelity.Complete(s3, bucket, Obj, uid, one, three), "expected a refusal, the call succeeded");
        var expected = (
            "InvalidPartOrder",
            "The list of parts was not in ascending order or did not have consecutive part numbers. " +
            "The parts list must be specified in order by part number, and must not have any gaps.");
        Ensure(got == expected, $"completing parts 1 and 3 on a directory bucket answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(expected)}");

        var head = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, Obj));
        var state = head is null ? "<object>" : S3Fidelity.Botocore(head).Code;
        Ensure(state == "404", $"HeadObject after the refused completion answered {Py.Repr(state)}, expected a 404");

        var two = await Part(s3, bucket, uid, 2, Middle);
        await S3Fidelity.Complete(s3, bucket, Obj, uid, one, two, three);
        var body = await S3Fidelity.GetBytes(s3, bucket, Obj);
        Ensure(
            body.SequenceEqual([.. Lead, .. Middle, .. Last]),
            $"the directory bucket assembled {body.Length} bytes from parts 1-3, expected {Lead.Length + Middle.Length + Last.Length} in part order");
    }

    private static async Task<string> StartUpload(FidelityContext ctx, Amazon.S3.IAmazonS3 s3, string bucket)
    {
        var uid = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Obj })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, Obj, uid));
        return uid;
    }

    private static async Task<PartETag> Part(Amazon.S3.IAmazonS3 s3, string bucket, string uid, int number, byte[] data) =>
        S3Fidelity.Part(number, await S3Fidelity.UploadPartETag(s3, bucket, Obj, uid, number, data));
}
