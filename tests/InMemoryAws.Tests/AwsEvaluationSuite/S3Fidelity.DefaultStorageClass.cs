using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the bucket default storage class ports share.</summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>s3.put_bucket_default_storage_class(Bucket=..., DefaultStorageClassConfiguration={"DefaultStorageClass": value})</c>;
    /// a null <paramref name="value"/> sends the configuration with no class (<c>{}</c>).
    /// </summary>
    public static Task<PutBucketDefaultStorageClassResponse> SetDefaultStorageClass(IAmazonS3 s3, string bucket, string? value)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var configuration = new DefaultStorageClassConfiguration();
        if (value is not null)
        {
            configuration.DefaultStorageClass = new BucketDefaultStorageClass(value);
        }

        return s3.PutBucketDefaultStorageClassAsync(new PutBucketDefaultStorageClassRequest
        {
            BucketName = bucket,
            DefaultStorageClassConfiguration = configuration,
        });
    }

    /// <summary>
    /// PutBucketDefaultStorageClass as a signed raw request carrying <paramref name="value"/> exactly as
    /// given, as boto3 sends a value outside the enum's spelling: the status and, for a refusal, S3's code
    /// and message.
    /// </summary>
    public static Task<(int Status, string? Code, string? Message)> SetDefaultStorageClassRaw(FidelityContext ctx, string bucket, string value)
    {
        var body = System.Text.Encoding.UTF8.GetBytes(
            "<DefaultStorageClassConfiguration xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">" +
            $"<DefaultStorageClass>{value}</DefaultStorageClass></DefaultStorageClassConfiguration>");
#pragma warning disable CA5351 // Content-MD5, not security.
        var md5 = Convert.ToBase64String(System.Security.Cryptography.MD5.HashData(body));
#pragma warning restore CA5351
        return SignedRaw(ctx, "PUT", bucket, null, [("default-storage-class", "")], new Dictionary<string, string> { ["Content-MD5"] = md5 }, body);
    }

    /// <summary><c>s3.get_bucket_default_storage_class(Bucket=...)["DefaultStorageClassConfiguration"]["DefaultStorageClass"]</c>.</summary>
    public static async Task<string?> DefaultStorageClass(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var answer = await s3.GetBucketDefaultStorageClassAsync(new GetBucketDefaultStorageClassRequest { BucketName = bucket });
        return answer.DefaultStorageClassConfiguration?.DefaultStorageClass?.Value;
    }

    /// <summary>
    /// <c>s3.head_object(Bucket=..., Key=...).get("StorageClass", "STANDARD")</c>: HeadObject leaves
    /// <c>x-amz-storage-class</c> out for STANDARD objects.
    /// </summary>
    public static async Task<string> StoredStorageClass(IAmazonS3 s3, string bucket, string key)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return (await s3.GetObjectMetadataAsync(bucket, key)).StorageClass?.Value ?? "STANDARD";
    }
}
