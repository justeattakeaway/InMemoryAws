// Translated from behavioral/s3/check_lifecycle_transition_minimum_size_256k_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-transition-minimum-size-256k-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleTransitionMinimumSize256kRejected
{
    private const string Unknown = "all_storage_classes_256K";

    /// <summary>
    /// A TransitionDefaultMinimumObjectSize naming a 256K floor is refused and the stored rules keep
    /// their value, while the enum's upper-cased spelling is accepted and stored in canonical form.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-transition-minimum-size-256k-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lcsize-");

        await Put(s3, bucket, "first", "cold/", "varies_by_storage_class");
        await Settled(s3, bucket, "first", "varies_by_storage_class");

        // Positive control: the enum matches regardless of case and stores the canonical spelling.
        var folded = await Put(s3, bucket, "second", "warm/", "ALL_STORAGE_CLASSES_128K");
        Ensure(
            folded.TransitionDefaultMinimumObjectSize?.Value == "all_storage_classes_128K",
            "the upper-cased value was answered with "
            + $"{Py.Repr(folded.TransitionDefaultMinimumObjectSize?.Value)}, expected 'all_storage_classes_128K'");
        await Settled(s3, bucket, "second", "all_storage_classes_128K");

        var got = await S3Fidelity.ErrorPair(() => Put(s3, bucket, "third", "frozen/", Unknown), "the request was expected to be refused but returned");
        (string?, string?) want = ("InvalidRequest", $"Invalid TransitionDefaultMinimumObjectSize found: {Unknown}");
        Ensure(got == want, $"the 256K value answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");

        var kept = await s3.GetLifecycleConfigurationAsync(new GetLifecycleConfigurationRequest { BucketName = bucket });
        List<string> keptIds = [.. (kept.Configuration?.Rules ?? []).Select(r => r.Id)];
        Ensure(keptIds.SequenceEqual(["second"]), $"after the refusal the bucket holds rules {Py.Repr(keptIds)}, expected only 'second'");
        Ensure(
            kept.TransitionDefaultMinimumObjectSize?.Value == "all_storage_classes_128K",
            "after the refusal the stored minimum size is "
            + $"{Py.Repr(kept.TransitionDefaultMinimumObjectSize?.Value)}, expected 'all_storage_classes_128K'");
    }

    private static Task<PutLifecycleConfigurationResponse> Put(IAmazonS3 s3, string bucket, string ruleId, string prefix, string size) =>
        s3.PutLifecycleConfigurationAsync(new PutLifecycleConfigurationRequest
        {
            BucketName = bucket,
            Configuration = new LifecycleConfiguration { Rules = [S3Fidelity.TransitionRule(ruleId, prefix, [(30, "STANDARD_IA")])] },
            TransitionDefaultMinimumObjectSize = new TransitionDefaultMinimumObjectSize(size),
        });

    /// <summary><c>_settled</c>: GetBucketLifecycleConfiguration, polled until it holds only the rule with the size.</summary>
    private static async Task Settled(IAmazonS3 s3, string bucket, string ruleId, string size, int attempts = 8)
    {
        object? last = null;
        for (var n = 0; n < attempts; n++)
        {
            var (response, error) = await FidelityContext.Capture(() => s3.GetLifecycleConfigurationAsync(new GetLifecycleConfigurationRequest { BucketName = bucket }));
            if (response is null)
            {
                throw Fail($"GetBucketLifecycleConfiguration raised {error?.Code}");
            }

            List<string> ids = [.. (response.Configuration?.Rules ?? []).Select(r => r.Id)];
            last = new List<object?> { ids, response.TransitionDefaultMinimumObjectSize?.Value };
            if (ids.SequenceEqual([ruleId]) && response.TransitionDefaultMinimumObjectSize?.Value == size)
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, n), 8)));
        }

        throw Fail($"rule {Py.Repr(ruleId)} with size {Py.Repr(size)} never became visible; last {Py.Repr(last)}");
    }
}
