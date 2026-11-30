// Translated from behavioral/s3/check_directory_bucket_delete_with_a_stored_object_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-delete-with-a-stored-object-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDeleteWithAStoredObjectRejected
{
    /// <summary>Availability Zone IDs that host S3 Express One Zone directory buckets, one per Region.</summary>
    private static readonly Dictionary<string, string> ZoneIds = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az1",
        ["eu-west-1"] = "euw1-az1",
        ["eu-central-1"] = "euc1-az1",
        ["ap-northeast-1"] = "apne1-az4",
    };

    /// <summary>
    /// DeleteBucket on a directory bucket that still stores an object is refused BucketNotEmpty and
    /// the object stays readable; once the object is deleted, the same DeleteBucket succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-delete-with-a-stored-object-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        Ensure(ZoneIds.TryGetValue(ctx.Region, out var zone), $"no directory-bucket zone ID listed for region {Py.Repr(ctx.Region)}");
        var admin = ctx.S3Control;
        var data = ctx.S3;
        var bucket = $"{FidelityContext.UniqueName("sim2real-dbfull-")}--{zone}--x-s3";
        const string key = "reports/2024/summary.csv";
        var payload = "region,total\nwest,42\n"u8.ToArray();

        await S3Fidelity.CreateDirectoryBucketRaw(admin, bucket, zone);
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(admin, bucket));
        await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(payload) });
        ctx.OnCleanup(() => RemoveKey(data, bucket, key));

        var got = await S3Fidelity.ClientError(() => admin.DeleteBucketAsync(bucket), "the call was expected to be refused but returned a success");
        var (code, message) = got;
        Ensure(code == "BucketNotEmpty", $"DeleteBucket on a bucket holding one object answered {S3Fidelity.Repr(got)}");
        Ensure(message == "The bucket you tried to delete is not empty", $"the refusal's message was {Py.Repr(message)}");

        Ensure((await S3Fidelity.DirectoryBucketNames(admin)).Contains(bucket), "the refused DeleteBucket removed the bucket from ListDirectoryBuckets");
        var kept = await S3Fidelity.GetBytes(data, bucket, key);
        Ensure(kept.SequenceEqual(payload), $"after the refused delete the object read {Py.Repr(kept)}, expected {Py.Repr(payload)}");

        await data.DeleteObjectAsync(bucket, key);
        var listing = await data.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket });
        Ensure(listing.KeyCount == 0, $"the emptied bucket still lists {Py.Repr(S3Fidelity.SortedKeys(listing))}");
        await admin.DeleteBucketAsync(bucket);

        // A deleted bucket may stay listed for a while, but it serves no further request.
        ctx.OnCleanup(() => RemoveKey(data, bucket, "after-delete.txt"));
        var (goneCode, goneMessage) = await S3Fidelity.ClientError(
            () => data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "after-delete.txt", ContentBody = "x" }),
            "the call was expected to be refused but returned a success");
        Ensure(goneCode == "NoSuchBucket", $"a write to the deleted bucket answered code {Py.Repr(goneCode)}");
        Ensure(goneMessage == "The specified bucket does not exist.", $"a write to the deleted bucket answered message {Py.Repr(goneMessage)}");
    }

    private static async Task RemoveKey(Amazon.S3.IAmazonS3 data, string bucket, string key)
    {
        try
        {
            await data.DeleteObjectAsync(bucket, key);
        }
        catch (Amazon.S3.AmazonS3Exception ex) when (ex.ErrorCode is "NoSuchBucket" or "NoSuchKey")
        {
        }
    }
}
