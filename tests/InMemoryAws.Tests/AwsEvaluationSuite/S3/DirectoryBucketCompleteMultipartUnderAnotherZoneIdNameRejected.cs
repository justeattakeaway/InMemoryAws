// Translated from behavioral/s3/check_directory_bucket_complete_multipart_under_another_zone_id_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-complete-multipart-under-another-zone-id-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketCompleteMultipartUnderAnotherZoneIdNameRejected
{
    /// <summary>
    /// Zone IDs that host S3 Express One Zone, per Region. A zone ID names the same physical zone in
    /// every account, unlike a zone name.
    /// </summary>
    private static readonly Dictionary<string, string[]> ExpressZones = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["eu-central-1"] = ["euc1-az1", "euc1-az2"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
    };

    /// <summary>Exactly 5 MiB, the smallest non-final part.</summary>
    private static readonly byte[] FirstPart = [.. Enumerable.Repeat(Enumerable.Range(0, 256).Select(i => (byte)i), 5 * 1024 * 4).SelectMany(b => b)];

    private static readonly byte[] LastPart = S3Fidelity.RepeatText("closing-part:", 77);

    /// <summary>
    /// A directory bucket is addressed by base--zone-id--x-s3, so completing an upload under the same
    /// base with another zone ID is refused and leaves the upload open; the real name then completes it.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-complete-multipart-under-another-zone-id-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        Ensure(ExpressZones.TryGetValue(ctx.Region, out var zones) && zones.Length >= 2, $"no two S3 Express zone IDs listed for {Py.Repr(ctx.Region)}");
        var s3 = ctx.S3;
        var plain = ctx.S3Control;
        var baseName = FidelityContext.UniqueName("sim2real-dzmpu-");
        var (bucket, zone) = await S3Fidelity.CreateDirectoryBucket(ctx, plain, baseName, zones);
        var otherZone = zones.First(z => z != zone);
        var wrongName = $"{baseName}--{otherZone}--x-s3";
        const string key = "uploads/assembled.bin";

        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var parts = new List<PartETag>();
        foreach (var (number, body) in new[] { (1, FirstPart), (2, LastPart) })
        {
            parts.Add(S3Fidelity.Part(number, await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, number, body)));
        }

        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.Complete(plain, wrongName, key, uploadId, [.. parts]),
            "the call was expected to be refused but returned a success");
        Ensure(got == ("NoSuchBucket", "The specified bucket does not exist."), $"completing under the other zone's name gave {S3Fidelity.Repr(got)}, expected NoSuchBucket");

        var openIds = (await OpenUploadsOfBucket()).Where(u => u.Key == key).Select(u => u.UploadId).ToList();
        Ensure(
            openIds.SequenceEqual([uploadId]),
            $"after the refused completion the bucket lists {openIds.Count} open upload(s) for the key, expected exactly the one started");
        var absent = await S3Fidelity.ClientError(() => s3.GetObjectMetadataAsync(bucket, key), "the call was expected to be refused but returned a success");
        Ensure(absent.Code == "404", $"the key exists after the refused completion: {S3Fidelity.Repr(absent)}");

        await S3Fidelity.Complete(s3, bucket, key, uploadId, [.. parts]);
        var stored = await S3Fidelity.GetBytes(s3, bucket, key);
        byte[] want = [.. FirstPart, .. LastPart];
        Ensure(stored.SequenceEqual(want), $"the completed object reads {stored.Length} bytes, expected the {want.Length}-byte concatenation");

        async Task<List<MultipartUpload>> OpenUploadsOfBucket() =>
            (await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket })).MultipartUploads ?? [];
    }
}
