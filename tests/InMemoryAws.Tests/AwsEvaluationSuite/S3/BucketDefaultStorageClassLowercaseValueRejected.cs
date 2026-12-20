// Translated from behavioral/s3/check_bucket_default_storage_class_lowercase_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-default-storage-class-lowercase-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketDefaultStorageClassLowercaseValueRejected
{
    private const string Check = "bucket-default-storage-class-lowercase-value-rejected";

    private static readonly (string? Code, string? Message) Refusal =
        ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema");

    /// <summary>Write <paramref name="key"/> with no storage class header and return the class S3 stored it in.</summary>
    private static async Task<string> WriteAndClassify(IAmazonS3 s3, string bucket, string key)
    {
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Encoding.UTF8.GetBytes(key)) });

        // HeadObject omits x-amz-storage-class for an object stored as STANDARD.
        return await S3Fidelity.StoredStorageClass(s3, bucket, key);
    }

    /// <summary>
    /// The bucket default storage class matches its values case-sensitively: a lowercase 'standard'
    /// is refused, the stored default and new writes' class do not move, and 'STANDARD' then applies.
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-default-storage-class-lowercase-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dsccase-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3Fidelity.SetDefaultStorageClass(s3, bucket, "INTELLIGENT_TIERING");
        Ensure(await S3Fidelity.DefaultStorageClass(s3, bucket) == "INTELLIGENT_TIERING", "the uppercase value did not read back");

        // The .NET SDK sends a class it knows in its own spelling, so the lowercase one goes as boto3 sends it.
        var (status, code, message) = await S3Fidelity.SetDefaultStorageClassRaw(ctx, bucket, "standard");
        Ensure(status >= 300, $"the call was accepted, answering HTTP {status}");
        var got = (code, message);
        Ensure(got == Refusal, $"a lowercase 'standard' default answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Refusal)}");

        var kept = await S3Fidelity.DefaultStorageClass(s3, bucket);
        Ensure(kept == "INTELLIGENT_TIERING", $"after the refusal the default read {Py.Repr(kept)}");
        var landed = await WriteAndClassify(s3, bucket, "after-refusal.txt");
        Ensure(landed == "INTELLIGENT_TIERING", $"an object written after the refused change was stored as {Py.Repr(landed)}");

        await S3Fidelity.SetDefaultStorageClass(s3, bucket, "STANDARD");
        var restored = await S3Fidelity.DefaultStorageClass(s3, bucket);
        Ensure(restored == "STANDARD", $"the uppercase STANDARD default read back as {Py.Repr(restored)}");
        var later = await WriteAndClassify(s3, bucket, "after-standard.txt");
        Ensure(later == "STANDARD", $"an object written after STANDARD was set was stored as {Py.Repr(later)}");
    }
}
