// Translated from behavioral/s3/check_directory_bucket_complete_multipart_with_nonconsecutive_part_numbers_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-complete-multipart-with-nonconsecutive-part-numbers-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketCompleteMultipartWithNonconsecutivePartNumbersRejected
{
    /// <summary>Zone IDs that host S3 Express One Zone, per Region; IDs name the same physical zone in every account.</summary>
    private static readonly Dictionary<string, string[]> ExpressZones = new(StringComparer.Ordinal)
    {
        ["us-west-2"] = ["usw2-az1", "usw2-az3", "usw2-az4"],
        ["us-east-1"] = ["use1-az4", "use1-az5", "use1-az6"],
        ["us-east-2"] = ["use2-az1", "use2-az2"],
        ["eu-west-1"] = ["euw1-az1", "euw1-az3"],
        ["ap-northeast-1"] = ["apne1-az1", "apne1-az4"],
    };

    private const string Key = "assembled.bin";

    /// <summary>Every part but the last must be at least 5 MiB.</summary>
    private const int MinPart = 5 * 1024 * 1024;

    private static readonly (string, string) Refusal = (
        "InvalidPartOrder",
        "The list of parts was not in ascending order or did not have consecutive part numbers. " +
        "The parts list must be specified in order by part number, and must not have any gaps.");

    /// <summary>
    /// A directory bucket refuses to complete a multipart upload from parts 1 and 3, keeps the upload
    /// and its parts, and completes it once part 2 fills the gap, joining the parts in number order.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-complete-multipart-with-nonconsecutive-part-numbers-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var admin = ctx.S3Control;
        var data = ctx.S3;
        Ensure(ExpressZones.TryGetValue(ctx.Region, out var zones), $"no S3 Express One Zone zone IDs listed for Region {Py.Repr(ctx.Region)}");
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, admin, FidelityContext.UniqueName("sim2real-dbmpu-"), zones);

        var (first, second, third) = (Fill(1, MinPart), Fill(2, MinPart), Fill(3, 2048));
        var uploadId = (await data.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key })).UploadId;
        var etags = new Dictionary<int, string>();
        foreach (var (number, chunk) in new[] { (1, first), (3, third) })
        {
            etags[number] = await S3Fidelity.UploadPartETag(data, bucket, Key, uploadId, number, chunk);
        }

        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.Complete(data, bucket, Key, uploadId, [.. new[] { 1, 3 }.Select(n => S3Fidelity.Part(n, etags[n]))]),
            "expected a refusal, the call succeeded");
        Ensure(got == Refusal, $"completing from parts 1 and 3 answered {S3Fidelity.Repr(got)}, want {S3Fidelity.Repr(Refusal)}");

        var missing = await S3Fidelity.ClientError(() => data.GetObjectAsync(bucket, Key), "expected a refusal, the call succeeded");
        Ensure(missing == ("NoSuchKey", "The specified key does not exist."), $"after the refusal a read of the key answered {S3Fidelity.Repr(missing)}, want NoSuchKey");
        var numbers = await StoredPartNumbers(data, bucket, uploadId);
        Ensure(numbers.SequenceEqual([1, 3]), $"after the refusal the upload lists parts {Py.Repr(numbers)}, want [1, 3]");

        etags[2] = await S3Fidelity.UploadPartETag(data, bucket, Key, uploadId, 2, second);
        await S3Fidelity.Complete(data, bucket, Key, uploadId, [.. new[] { 1, 2, 3 }.Select(n => S3Fidelity.Part(n, etags[n]))]);
        var body = await S3Fidelity.GetBytes(data, bucket, Key);
        byte[] want = [.. first, .. second, .. third];
        Ensure(body.Length == want.Length, $"the completed object is {body.Length} bytes, want {want.Length}");
        Ensure(body.SequenceEqual(want), "the completed object's bytes are not parts 1, 2 and 3 joined in number order");
    }

    private static byte[] Fill(int seed, int size)
    {
        var block = Enumerable.Range(0, 4096).Select(i => (byte)((seed * 31 + i) % 256)).ToArray();
        var result = new byte[size];
        for (var i = 0; i < size; i++)
        {
            result[i] = block[i % block.Length];
        }

        return result;
    }

    private static async Task<List<int>> StoredPartNumbers(Amazon.S3.IAmazonS3 data, string bucket, string uploadId)
    {
        var numbers = new List<int>();
        int? marker = null;
        while (true)
        {
            var page = await data.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId, PartNumberMarker = marker?.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            numbers.AddRange((page.Parts ?? []).Select(p => p.PartNumber ?? 0));
            if (page.IsTruncated != true)
            {
                break;
            }

            marker = page.NextPartNumberMarker;
        }

        numbers.Sort();
        return numbers;
    }
}
