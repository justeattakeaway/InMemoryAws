// Translated from behavioral/s3/check_restore_of_a_standard_noncurrent_version_rejected_beside_an_archived_current.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-of-a-standard-noncurrent-version-rejected-beside-an-archived-current</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreOfAStandardNoncurrentVersionRejectedBesideAnArchivedCurrent
{
    private const string Check = "restore-of-a-standard-noncurrent-version-rejected-beside-an-archived-current";

    /// <summary>
    /// RestoreObject judges the storage class of the version it names: a STANDARD noncurrent
    /// version is refused with InvalidObjectState though the key's current version is GLACIER.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_RestoreObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.restore-of-a-standard-noncurrent-version-rejected-beside-an-archived-current")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rstver-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);

        const string key = "records/mixed-classes.txt";
        var standardBody = "kept in the standard class"u8.ToArray();
        var standardV = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(standardBody) })).VersionId;
        var glacierV = (await S3Fidelity.PutArchived(s3, bucket, key, "moved to the archive class"u8.ToArray())).VersionId;
        var current = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key });
        Ensure(
            current.VersionId == glacierV && current.StorageClass?.Value == "GLACIER",
            $"the key's current version reads StorageClass={Py.Repr(current.StorageClass?.Value)}");

        var got = await S3Fidelity.ErrorPair(() => Restore(s3, bucket, key, standardV), "expected a refusal, got a success");
        Ensure(
            got == ("InvalidObjectState", "Restore is not allowed for the object's current storage class"),
            $"RestoreObject on the STANDARD noncurrent version answered {S3Fidelity.Repr(got)}");
        var (_, oldHead) = await Head(s3, bucket, key, standardV);
        Ensure(
            !oldHead.ContainsKey("x-amz-restore") && !oldHead.ContainsKey("x-amz-storage-class"),
            $"the refused restore marked the STANDARD version: Restore={Py.Repr(oldHead.GetValueOrDefault("x-amz-restore"))}, " +
            $"StorageClass={Py.Repr(oldHead.GetValueOrDefault("x-amz-storage-class"))}");
        using (var old = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = standardV }))
        {
            var oldBody = await S3Fidelity.ReadBody(old);
            Ensure(oldBody.SequenceEqual(standardBody), $"the STANDARD version now reads {Py.Repr(oldBody)}");
        }

        var resp = await Restore(s3, bucket, key, glacierV);
        Ensure((int)resp.HttpStatusCode == 202, $"RestoreObject on the archived current version answered HTTP {(int)resp.HttpStatusCode}");
        var clock = FidelityTime.StartNew();
        string? restore;
        while (true)
        {
            (_, var headers) = await Head(s3, bucket, key, glacierV);
            restore = headers.GetValueOrDefault("x-amz-restore");
            if (!string.IsNullOrEmpty(restore))
            {
                break;
            }

            Ensure(clock.Elapsed.TotalSeconds <= 60, "the accepted restore never showed a Restore header within 60s");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(restore.StartsWith("ongoing-request=", StringComparison.Ordinal), $"the archived version reads Restore={Py.Repr(restore)}");
        var (_, oldAfter) = await Head(s3, bucket, key, standardV);
        Ensure(!oldAfter.ContainsKey("x-amz-restore"), $"restoring the GLACIER version marked the STANDARD one with {Py.Repr(oldAfter.GetValueOrDefault("x-amz-restore"))}");
    }

    /// <summary><c>s3.restore_object(..., VersionId=version, RestoreRequest={"Days": 1, "GlacierJobParameters": {"Tier": "Standard"}})</c>.</summary>
    private static Task<RestoreObjectResponse> Restore(AmazonS3Client s3, string bucket, string key, string version) =>
        s3.RestoreObjectAsync(new RestoreObjectRequest { BucketName = bucket, Key = key, VersionId = version, Days = 1, Tier = GlacierJobTier.Standard });

    private static Task<(GetObjectMetadataResponse Response, Dictionary<string, string> Headers)> Head(AmazonS3Client s3, string bucket, string key, string version) =>
        S3Fidelity.WithHeaders(s3, () => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, VersionId = version }));
}
