// Translated from behavioral/s3/check_mbes_deleting_a_delete_marker_restores_the_previous_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-deleting-a-delete-marker-restores-the-previous-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesDeletingADeleteMarkerRestoresThePreviousVersion
{
    private static readonly byte[] File1 = "sample content 1"u8.ToArray();
    private static readonly byte[] File2 = "sample content 2"u8.ToArray();
    private const string NoSuchKeyMsg = "The specified key does not exist.";

    /// <summary>
    /// Deleting a delete marker by its version id restores the key: the newest surviving data version
    /// becomes current and is flagged latest, and DeleteObjects reports the removal as a marker
    /// deletion of that exact id.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-deleting-a-delete-marker-restores-the-previous-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "auth");
        var service = bucket.Split("-service-", 2)[0];
        var key = $"{service}-file1.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(File1) });
        var newest = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(File2) })).VersionId;
        var marker = (await s3.DeleteObjectAsync(bucket, key)).VersionId;
        var exc = await S3Fidelity.Error(() => s3.GetObjectAsync(bucket, key), "expected the call to be rejected, but it succeeded");
        Ensure(exc.Code == "NoSuchKey", $"behind the marker the key must read NoSuchKey; got {Py.Repr(exc.Code)}");
        Ensure(exc.Message == NoSuchKeyMsg, $"expected message {Py.Repr(NoSuchKeyMsg)}, got {Py.Repr(exc.Message)}");

        var output = await s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = [new KeyVersion { Key = key, VersionId = marker }] });
        var deleted = (output.DeletedObjects ?? []).Select(d => new Dictionary<string, object?>
        {
            ["Key"] = d.Key,
            ["VersionId"] = d.VersionId,
            ["DeleteMarker"] = d.DeleteMarker,
            ["DeleteMarkerVersionId"] = d.DeleteMarkerVersionId,
        }).ToList();
        var want = new List<Dictionary<string, object?>>
        {
            new() { ["Key"] = key, ["VersionId"] = marker, ["DeleteMarker"] = true, ["DeleteMarkerVersionId"] = marker },
        };
        Ensure(Py.Equal(deleted, want), $"removing the marker must be reported as a marker deletion of that id; got {Py.Repr(deleted)}");

        using (var got = await s3.GetObjectAsync(bucket, key))
        {
            Ensure(got.VersionId == newest, $"the newest data version {Py.Repr(newest)} must be current; got {Py.Repr(got.VersionId)}");
            Ensure((await S3Fidelity.ReadBody(got)).SequenceEqual(File2), "the restored current object must carry the newest bytes");
        }

        var latest = (await Entries(s3, bucket)).Where(e => e.IsLatest).ToList();
        Ensure(
            latest.SequenceEqual([("version", key, newest, true)]),
            $"exactly the newest data version must be flagged latest; got {Py.Repr(latest.Select(e => new object?[] { e.Kind, e.Key, e.VersionId, e.IsLatest }).ToList())}");
    }

    /// <summary>
    /// <c>_bucket(ctx, label)</c>: a service bucket with public access blocked, SSE-S3 and versioning,
    /// its purge-and-delete registered straight after the create.
    /// </summary>
    private static async Task<string> Bucket(FidelityContext ctx, string label)
    {
        var s3 = ctx.S3;
        var name = await S3Fidelity.CreateBucket(ctx, $"sim2real-mbes-{label}-service-");
        await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest
        {
            BucketName = name,
            PublicAccessBlockConfiguration = new PublicAccessBlockConfiguration
            {
                BlockPublicAcls = true,
                IgnorePublicAcls = true,
                BlockPublicPolicy = true,
                RestrictPublicBuckets = true,
            },
        });
        await s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = name,
            ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
            {
                ServerSideEncryptionRules =
                [
                    new ServerSideEncryptionRule
                    {
                        ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AES256 },
                    },
                ],
            },
        });
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = name,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });
        return name;
    }

    /// <summary>
    /// <c>_entries(ctx, bucket)</c>: every version then every delete marker, as (kind, key,
    /// version_id, is_latest), each list in the order S3 returned it.
    /// </summary>
    private static async Task<List<(string Kind, string Key, string VersionId, bool IsLatest)>> Entries(IAmazonS3 s3, string bucket)
    {
        var listing = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket });
        var all = listing.Versions ?? [];
        return
        [
            .. all.Where(v => v.IsDeleteMarker != true).Select(v => ("version", v.Key, v.VersionId, v.IsLatest == true)),
            .. all.Where(v => v.IsDeleteMarker == true).Select(v => ("marker", v.Key, v.VersionId, v.IsLatest == true)),
        ];
    }
}
