// Translated from behavioral/s3/check_s3_lifecycle_tag_transition_default_minimum_object_size_rejects_an_undefined_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-transition-default-minimum-object-size-rejects-an-undefined-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagTransitionDefaultMinimumObjectSizeRejectsAnUndefinedValue
{
    private const string Check = "s3-lifecycle-tag-transition-default-minimum-object-size-rejects-an-undefined-value";

    /// <summary>Not one of the enum's two members.</summary>
    private const string InvalidSize = "nonexistent_storage_class";

    /// <summary>
    /// A TransitionDefaultMinimumObjectSize value outside the enum is refused, the prior value intact.
    /// The setting travels as a request header beside the XML body, so a validator that only checks
    /// the rule document can accept a value the enum does not define.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-transition-default-minimum-object-size-rejects-an-undefined-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx, Check);
        var rule = Expiring("expire-tagged", TagFilter(ShouldDelete()), 1);

        // Positive control first, so the refusal below is judged against a bucket that demonstrably
        // accepts the neighbouring valid header value.
        var control = await Put(s3, bucket, rule, "varies_by_storage_class");
        Ensure(
            control.TransitionDefaultMinimumObjectSize?.Value == "varies_by_storage_class",
            $"a recognised varies_by_storage_class put must be echoed; got {Py.Repr(control.TransitionDefaultMinimumObjectSize?.Value)}");
        var before = await Poll(
            () => Read(s3, bucket),
            b => (string?)b.GetValueOrDefault("TransitionDefaultMinimumObjectSize") == "varies_by_storage_class",
            "the control value is readable");

        // Break exactly one thing: a value the enum does not define.
        var got = await Error(() => Put(s3, bucket, rule, InvalidSize), "the call succeeded; real AWS rejects it, so there is no error");
        (string?, string?) want = ("InvalidRequest", $"Invalid TransitionDefaultMinimumObjectSize found: {InvalidSize}");
        Ensure(
            got == want,
            "an undefined TransitionDefaultMinimumObjectSize must be refused with code and message "
            + $"{S3Fidelity.Repr(want)}; got {S3Fidelity.Repr(got)}");
        var after = await Read(s3, bucket);
        Ensure(
            Py.Equal(after, before),
            $"the refused put must leave the stored configuration untouched; it was {Py.Repr(before)} and is now {Py.Repr(after)}");
    }

    /// <summary><c>_put_rules(s3, bucket, [rule], TransitionDefaultMinimumObjectSize=size)</c>.</summary>
    private static Task<PutLifecycleConfigurationResponse> Put(IAmazonS3 s3, string bucket, LifecycleRule rule, string size) =>
        s3.PutLifecycleConfigurationAsync(new PutLifecycleConfigurationRequest
        {
            BucketName = bucket,
            Configuration = new LifecycleConfiguration { Rules = [rule] },
            TransitionDefaultMinimumObjectSize = new TransitionDefaultMinimumObjectSize(size),
        });
}
