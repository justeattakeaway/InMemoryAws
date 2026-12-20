// Translated from behavioral/s3/check_self_copy_without_a_class_header_is_admitted_once_a_bucket_default_is_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.self-copy-without-a-class-header-is-admitted-once-a-bucket-default-is-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class SelfCopyWithoutAClassHeaderIsAdmittedOnceABucketDefaultIsSet
{
    private const string Check = "self-copy-without-a-class-header-is-admitted-once-a-bucket-default-is-set";
    private const string Key = "archive/statement-07.txt";

    private static readonly (string? Code, string? Message) IllegalSelfCopy = (
        "InvalidRequest",
        "This copy request is illegal because it is trying to copy an object to itself without "
        + "changing the object's metadata, storage class, website redirect location or encryption "
        + "attributes.");

    private static byte[] Body => "opening balance 120\nclosing balance 95\n"u8.ToArray();

    /// <summary>
    /// A self-copy with no class header, refused in a bucket never given a default, is admitted
    /// once one is set: it moves a STANDARD object into INTELLIGENT_TIERING, back, and repeats under STANDARD.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/bucket-default-storage-class.html
    /// </summary>
    [Test]
    [DisplayName("s3.self-copy-without-a-class-header-is-admitted-once-a-bucket-default-is-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var plain = await BucketWithObject(ctx, s3, "sim2real-dscplain-");
        var plainBefore = await State(s3, plain);
        var got = await S3Fidelity.ErrorPair(() => SelfCopy(s3, plain), "the call was accepted");
        Ensure(got == IllegalSelfCopy, $"a self-copy in a bucket with no default configured answered {S3Fidelity.Repr(got)}");
        Ensure(await State(s3, plain) == plainBefore, "the refused self-copy changed the object");

        var tiered = await BucketWithObject(ctx, s3, "sim2real-dscself-");
        var (firstClass, firstEtag) = await State(s3, tiered);
        Ensure(firstClass == "STANDARD", $"the object written first is stored as {Py.Repr(firstClass)}");

        await SetDefault(s3, tiered, "INTELLIGENT_TIERING");
        await SelfCopy(s3, tiered);
        var moved = await State(s3, tiered);
        Ensure(
            moved == ("INTELLIGENT_TIERING", firstEtag),
            $"a self-copy under an INTELLIGENT_TIERING default left the object as {Py.Repr(moved.Class)}, ETag same={Py.Repr(moved.ETag == firstEtag)}");

        await SetDefault(s3, tiered, "STANDARD");
        await SelfCopy(s3, tiered);
        var back = await State(s3, tiered);
        Ensure(
            back == ("STANDARD", firstEtag),
            $"a self-copy under a STANDARD default left the object as {Py.Repr(back.Class)}, ETag same={Py.Repr(back.ETag == firstEtag)}");

        var repeat = await SelfCopy(s3, tiered);
        Ensure(repeat.ETag == firstEtag, "repeating the self-copy under a STANDARD default answered a different ETag");
        var final = await State(s3, tiered);
        Ensure(
            final == ("STANDARD", firstEtag),
            $"repeating the self-copy left the object as {Py.Repr(final.Class)}, ETag same={Py.Repr(final.ETag == firstEtag)}");
        var read = await S3Fidelity.GetBytes(s3, tiered, Key);
        Ensure(read.SequenceEqual(Body), $"the copied object read back {Py.Repr(read)}");
    }

    private static Task<CopyObjectResponse> SelfCopy(AmazonS3Client s3, string bucket) =>
        s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = Key, DestinationBucket = bucket, DestinationKey = Key });

    /// <summary><c>_bucket_with_object(ctx, s3, prefix)</c>: a tagged bucket of the check's own holding the key.</summary>
    private static async Task<string> BucketWithObject(FidelityContext ctx, AmazonS3Client s3, string prefix)
    {
        var bucket = await S3Fidelity.CreateBucket(ctx, prefix);
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(Body) });
        return bucket;
    }

    /// <summary><c>_state(s3, bucket)</c>: (storage class, ETag) as HeadObject reports them; no class header is STANDARD.</summary>
    private static async Task<(string Class, string ETag)> State(AmazonS3Client s3, string bucket)
    {
        var (head, headers) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = Key }));
        return (headers.GetValueOrDefault("x-amz-storage-class") ?? "STANDARD", head.ETag);
    }

    private static Task SetDefault(AmazonS3Client s3, string bucket, string value) =>
        s3.PutBucketDefaultStorageClassAsync(new PutBucketDefaultStorageClassRequest
        {
            BucketName = bucket,
            DefaultStorageClassConfiguration = new DefaultStorageClassConfiguration { DefaultStorageClass = value },
        });
}
