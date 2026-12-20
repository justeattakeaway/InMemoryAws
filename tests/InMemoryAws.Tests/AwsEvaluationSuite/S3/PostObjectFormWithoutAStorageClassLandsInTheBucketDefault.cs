// Translated from behavioral/s3/check_post_object_form_without_a_storage_class_lands_in_the_bucket_default.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-form-without-a-storage-class-lands-in-the-bucket-default</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectFormWithoutAStorageClassLandsInTheBucketDefault
{
    private const string Check = "post-object-form-without-a-storage-class-lands-in-the-bucket-default";
    private const string PlainKey = "uploads/form-plain.csv";
    private const string PinnedKey = "uploads/form-pinned.csv";
    private const string BeforeKey = "uploads/form-before-default.csv";

    /// <summary>
    /// A POST Object form with no storage class field is stored in the bucket's default class, a
    /// form that names a class keeps it, and an object written before the default changed keeps its own.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/bucket-default-storage-class.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-form-without-a-storage-class-lands-in-the-bucket-default")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var signer = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dscpost-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = BeforeKey, InputStream = new MemoryStream("day,count\n0,0\n"u8.ToArray()) });
        await s3.PutBucketDefaultStorageClassAsync(new PutBucketDefaultStorageClassRequest
        {
            BucketName = bucket,
            DefaultStorageClassConfiguration = new DefaultStorageClassConfiguration { DefaultStorageClass = "INTELLIGENT_TIERING" },
        });
        var stored = await s3.GetBucketDefaultStorageClassAsync(new GetBucketDefaultStorageClassRequest { BucketName = bucket });
        var defaultClass = stored.DefaultStorageClassConfiguration?.DefaultStorageClass?.ToString();
        Ensure(defaultClass == "INTELLIGENT_TIERING", $"the bucket default read back as {Py.Repr(defaultClass)}");

        var plainBody = "day,count\n1,17\n"u8.ToArray();
        var plainForm = await signer.CreatePresignedPostAsync(new CreatePresignedPostRequest
        {
            BucketName = bucket,
            Key = PlainKey,
            Expires = ctx.Time.GetUtcNow().UtcDateTime.AddSeconds(600),
        });
        var (status, body) = await S3Fidelity.PostForm(ctx, plainForm.Url, [.. plainForm.Fields], "form-plain.csv", plainBody);
        Ensure(status == 204, $"the form without a storage class answered {status}: {Py.Repr(Text(body))}");

        var pinnedBody = "day,count\n2,23\n"u8.ToArray();
        var pinnedForm = await signer.CreatePresignedPostAsync(new CreatePresignedPostRequest
        {
            BucketName = bucket,
            Key = PinnedKey,
            Fields = new Dictionary<string, string> { ["x-amz-storage-class"] = "STANDARD" },
            Conditions = [S3PostCondition.ExactMatch("x-amz-storage-class", "STANDARD")],
            Expires = ctx.Time.GetUtcNow().UtcDateTime.AddSeconds(600),
        });
        (status, body) = await S3Fidelity.PostForm(ctx, pinnedForm.Url, [.. pinnedForm.Fields], "form-pinned.csv", pinnedBody);
        Ensure(status == 204, $"the form naming STANDARD answered {status}: {Py.Repr(Text(body))}");

        var plainClass = await ClassOf(s3, bucket, PlainKey);
        Ensure(plainClass == "INTELLIGENT_TIERING", $"a form with no storage class field was stored as {Py.Repr(plainClass)}, not the bucket default");
        var pinnedClass = await ClassOf(s3, bucket, PinnedKey);
        Ensure(pinnedClass == "STANDARD", $"a form naming STANDARD was stored as {Py.Repr(pinnedClass)}; the form field should win");
        var beforeClass = await ClassOf(s3, bucket, BeforeKey);
        Ensure(beforeClass == "STANDARD", $"an object written before the default changed now reads {Py.Repr(beforeClass)}");

        var listed = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (var item in (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).S3Objects ?? [])
        {
            listed[item.Key] = item.StorageClass?.Value;
        }

        var expected = new SortedDictionary<string, string?>(StringComparer.Ordinal)
        {
            [BeforeKey] = "STANDARD",
            [PlainKey] = "INTELLIGENT_TIERING",
            [PinnedKey] = "STANDARD",
        };
        Ensure(listed.SequenceEqual(expected), $"ListObjectsV2 reported classes {Py.Repr(listed)}, expected {Py.Repr(expected)}");
        var read = await S3Fidelity.GetBytes(s3, bucket, PlainKey);
        Ensure(read.AsSpan().SequenceEqual(plainBody), $"the defaulted form upload read back {Py.Repr(read)}");
    }

    /// <summary><c>_class_of</c>: HeadObject omits x-amz-storage-class for an object stored as STANDARD.</summary>
    private static async Task<string> ClassOf(IAmazonS3 s3, string bucket, string key) =>
        (await s3.GetObjectMetadataAsync(bucket, key)).StorageClass?.Value is { Length: > 0 } value ? value : "STANDARD";

    /// <summary><c>resp.text[:300]</c>.</summary>
    private static string Text(byte[] body)
    {
        var text = Encoding.UTF8.GetString(body);
        return text.Length > 300 ? text[..300] : text;
    }
}
