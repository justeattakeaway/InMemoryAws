// Translated from behavioral/s3/check_unrestored_glacier_object_keeps_tags_and_attributes_live_while_its_bytes_are_withheld.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.unrestored-glacier-object-keeps-tags-and-attributes-live-while-its-bytes-are-withheld</summary>
[Category("AwsEvaluationSuite")]
public sealed class UnrestoredGlacierObjectKeepsTagsAndAttributesLiveWhileItsBytesAreWithheld
{
    private const string Check = "unrestored-glacier-object-keeps-tags-and-attributes-live-while-its-bytes-are-withheld";

    /// <summary>
    /// An unrestored GLACIER object withholds its bytes, yet its tags can be replaced and read and
    /// GetObjectAttributes reports its size, class and the SHA-256 of the bytes written.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/archived-objects.html
    /// </summary>
    [Test]
    [DisplayName("s3.unrestored-glacier-object-keeps-tags-and-attributes-live-while-its-bytes-are-withheld")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-glactag-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        const string key = "cold/report.csv";
        var payload = "quarter,total\nq1,17\nq2,23\nq3,31\n"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(payload),
            StorageClass = S3StorageClass.Glacier,
            ChecksumAlgorithm = ChecksumAlgorithm.SHA256,
            TagSet = [new Tag { Key = "stage", Value = "archived" }],
        });

        var err = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, key), "GetObject served the bytes of an unrestored GLACIER object");
        Ensure(
            err == ("InvalidObjectState", "The operation is not valid for the object's storage class"),
            $"GetObject on the archived object answered {S3Fidelity.Repr(err)}");
        var tags = await TagSet(s3, bucket, key);
        Ensure(Py.Repr(tags) == Py.Repr(new Dictionary<string, string> { ["stage"] = "archived" }), $"the tags written with the object read back as {Py.Repr(tags)}");

        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = key,
            Tagging = new Tagging { TagSet = [new Tag { Key = "stage", Value = "audited" }, new Tag { Key = "owner", Value = "finance" }] },
        });
        var replaced = await TagSet(s3, bucket, key);
        Ensure(
            replaced.Count == 2 && replaced.GetValueOrDefault("stage") == "audited" && replaced.GetValueOrDefault("owner") == "finance",
            $"PutObjectTagging on the archived object left tags {Py.Repr(replaced)}");

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = key,
            ObjectAttributes = [ObjectAttributes.ObjectSize, ObjectAttributes.StorageClass, ObjectAttributes.Checksum],
        });
        Ensure(attrs.ObjectSize == payload.Length, $"GetObjectAttributes reports ObjectSize {Py.Repr(attrs.ObjectSize)}, wrote {payload.Length}");
        Ensure(attrs.StorageClass?.Value == "GLACIER", $"GetObjectAttributes reports StorageClass {Py.Repr(attrs.StorageClass?.Value)}");
        var want = Convert.ToBase64String(SHA256.HashData(payload));
        var got = attrs.Checksum?.ChecksumSHA256;
        Ensure(got == want, $"ChecksumSHA256 is {Py.Repr(got)}, the bytes written hash to {Py.Repr(want)}");

        var (head, headers) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }));
        Ensure(
            head.StorageClass?.Value == "GLACIER" && !headers.ContainsKey("x-amz-restore"),
            $"tagging changed the object's state: StorageClass={Py.Repr(head.StorageClass?.Value)}, Restore={Py.Repr(headers.GetValueOrDefault("x-amz-restore"))}");
        var tagCount = headers.TryGetValue("x-amz-tagging-count", out var count) ? count : null;
        Ensure(tagCount == "2", $"HeadObject counts {Py.Repr(tagCount)} tags, expected 2");
    }

    /// <summary><c>_tag_set(s3, bucket, key)</c>: the object's tags as a dict.</summary>
    private static async Task<Dictionary<string, string>> TagSet(AmazonS3Client s3, string bucket, string key) =>
        (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging
            .ToDictionary(t => t.Key, t => t.Value);
}
