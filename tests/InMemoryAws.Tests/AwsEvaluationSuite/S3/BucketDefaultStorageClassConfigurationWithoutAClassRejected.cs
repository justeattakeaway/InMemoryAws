// Translated from behavioral/s3/check_bucket_default_storage_class_configuration_without_a_class_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-default-storage-class-configuration-without-a-class-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketDefaultStorageClassConfigurationWithoutAClassRejected
{
    private const string Check = "bucket-default-storage-class-configuration-without-a-class-rejected";

    private static readonly (string? Code, string? Message) Refusal =
        ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema");

    /// <summary>
    /// A DefaultStorageClassConfiguration with no DefaultStorageClass element is refused and leaves
    /// the stored default as it was; the same document carrying a class is then accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-default-storage-class-configuration-without-a-class-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The SDK refuses the empty document before sending it; the service's own answer is the subject.
        // (The .NET SDK sends it as given, so the same client serves.)
        var @unchecked = s3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dscempty-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3Fidelity.SetDefaultStorageClass(s3, bucket, "INTELLIGENT_TIERING");
        var first = await S3Fidelity.DefaultStorageClass(s3, bucket);
        Ensure(first == "INTELLIGENT_TIERING", $"the configured default read back as {Py.Repr(first)}");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.SetDefaultStorageClass(@unchecked, bucket, null), "the call was accepted");
        Ensure(got == Refusal, $"a configuration with no class answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Refusal)}");

        var after = await S3Fidelity.DefaultStorageClass(s3, bucket);
        Ensure(after == "INTELLIGENT_TIERING", $"the refused empty configuration changed the stored default to {Py.Repr(after)}");

        await S3Fidelity.SetDefaultStorageClass(@unchecked, bucket, "STANDARD");
        var final = await S3Fidelity.DefaultStorageClass(s3, bucket);
        Ensure(final == "STANDARD", $"the same request carrying STANDARD left the default at {Py.Repr(final)}");
    }
}
