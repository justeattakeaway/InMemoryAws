// Translated from behavioral/s3/check_bucket_default_storage_class_refuses_standard_ia_and_keeps_stored_class.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-default-storage-class-refuses-standard-ia-and-keeps-stored-class</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketDefaultStorageClassRefusesStandardIaAndKeepsStoredClass
{
    private const string Check = "bucket-default-storage-class-refuses-standard-ia-and-keeps-stored-class";

    /// <summary>
    /// A refused STANDARD_IA default leaves the stored default as GetBucketDefaultStorageClass
    /// reads it, INTELLIGENT_TIERING before and after the refusal, and STANDARD then reads back.
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-default-storage-class-refuses-standard-ia-and-keeps-stored-class")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-dscx-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3Fidelity.SetDefaultStorageClass(s3, bucket, "INTELLIGENT_TIERING");
        var before = await S3Fidelity.DefaultStorageClass(s3, bucket);
        Ensure(before == "INTELLIGENT_TIERING", $"the accepted default read back as {Py.Repr(before)}");

        await S3Fidelity.Error(
            () => S3Fidelity.SetDefaultStorageClass(s3, bucket, "STANDARD_IA"),
            "expected the call to be refused, but it succeeded");

        var after = await S3Fidelity.DefaultStorageClass(s3, bucket);
        Ensure(after == "INTELLIGENT_TIERING", $"the refused update left the default at {Py.Repr(after)}");

        await S3Fidelity.SetDefaultStorageClass(s3, bucket, "STANDARD");
        var final = await S3Fidelity.DefaultStorageClass(s3, bucket);
        Ensure(final == "STANDARD", $"the legal neighbour STANDARD read back as {Py.Repr(final)}");
    }
}
