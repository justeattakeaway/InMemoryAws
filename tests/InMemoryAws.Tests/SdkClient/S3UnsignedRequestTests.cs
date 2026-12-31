using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Shouldly;

namespace InMemoryAws.Tests.SdkClient;

/// <summary>
/// The operations S3 takes only with a digest of their body, from a client given no credentials: the SDK then signs
/// nothing and leaves the digest out.
/// </summary>
public sealed class S3UnsignedRequestTests
{
    private const string Bucket = "orders";

    [Test]
    public async Task DeleteObjectsDeletesEachKey()
    {
        using var s3 = new InMemoryAwsCloud().CreateS3Client();
        await s3.PutBucketAsync(Bucket);
        foreach (var key in new[] { "one", "two", "three" })
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = Bucket, Key = key, ContentBody = key });
        }

        var deleted = await s3.DeleteObjectsAsync(Delete("one", "two"));

        deleted.DeletedObjects.Select(o => o.Key).ShouldBe(["one", "two"], ignoreOrder: true);
        (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = Bucket })).S3Objects.ShouldHaveSingleItem().Key.ShouldBe("three");
    }

    [Test]
    public async Task ObjectLockSettingsArePut()
    {
        using var s3 = new InMemoryAwsCloud().CreateS3Client();
        await s3.PutBucketAsync(new PutBucketRequest { BucketName = Bucket, ObjectLockEnabledForBucket = true });
        var until = DateTime.UtcNow.AddDays(1);

        await s3.PutObjectLockConfigurationAsync(new PutObjectLockConfigurationRequest
        {
            BucketName = Bucket,
            ObjectLockConfiguration = new ObjectLockConfiguration
            {
                ObjectLockEnabled = ObjectLockEnabled.Enabled,
                Rule = new ObjectLockRule { DefaultRetention = new DefaultRetention { Mode = ObjectLockRetentionMode.Governance, Days = 1 } },
            },
        });
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = Bucket,
            Key = "locked",
            ContentBody = "x",
            ObjectLockMode = ObjectLockMode.Governance,
            ObjectLockRetainUntilDate = until,
        });
        await s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = Bucket,
            Key = "locked",
            Retention = new ObjectLockRetention { Mode = ObjectLockRetentionMode.Governance, RetainUntilDate = until.AddDays(1) },
        });
        await s3.PutObjectLegalHoldAsync(new PutObjectLegalHoldRequest
        {
            BucketName = Bucket,
            Key = "locked",
            LegalHold = new ObjectLockLegalHold { Status = ObjectLockLegalHoldStatus.On },
        });

        (await s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = Bucket, Key = "locked" })).LegalHold.Status.ShouldBe(ObjectLockLegalHoldStatus.On);
    }

    [Test]
    public async Task ADigestThatIsSentIsStillChecked()
    {
        using var s3 = new InMemoryAwsCloud().CreateS3Client();
        await s3.PutBucketAsync(Bucket);
        s3.BeforeRequestEvent += (_, args) => ((WebServiceRequestEventArgs)args).Headers["Content-MD5"] = Convert.ToBase64String(new byte[16]);

        var refused = await Should.ThrowAsync<AmazonS3Exception>(() => s3.DeleteObjectsAsync(Delete("one")));

        refused.ErrorCode.ShouldBe("BadDigest");
        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private static DeleteObjectsRequest Delete(params string[] keys) =>
        new() { BucketName = Bucket, Objects = [.. keys.Select(key => new KeyVersion { Key = key })] };
}
