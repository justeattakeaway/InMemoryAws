// Translated from behavioral/s3/check_s3_lcp_transition_default_minimum_object_size_reverts_to_default_when_a_later_put_omits_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-transition-default-minimum-object-size-reverts-to-default-when-a-later-put-omits-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpTransitionDefaultMinimumObjectSizeRevertsToDefaultWhenALaterPutOmitsIt
{
    private const string Check = "s3-lcp-transition-default-minimum-object-size-reverts-to-default-when-a-later-put-omits-it";
    private const string Default = "all_storage_classes_128K";
    private const string Explicit = "varies_by_storage_class";

    /// <summary>
    /// A lifecycle PUT that omits TransitionDefaultMinimumObjectSize resets an earlier explicit value
    /// to the default: each PUT replaces the whole configuration, header included.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-transition-default-minimum-object-size-reverts-to-default-when-a-later-put-omits-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx, Check, "sim2real-lcp-tdm-");

        var put = await s3.PutLifecycleConfigurationAsync(new PutLifecycleConfigurationRequest
        {
            BucketName = bucket,
            TransitionDefaultMinimumObjectSize = new TransitionDefaultMinimumObjectSize(Explicit),
            Configuration = new LifecycleConfiguration { Rules = [.. Rules()] },
        });
        Ensure(
            put.TransitionDefaultMinimumObjectSize?.Value == Explicit,
            $"an explicit {Explicit} PUT answered {Py.Repr(put.TransitionDefaultMinimumObjectSize?.Value)}");
        await S3LcpFidelity.SettledLifecycle(s3, bucket, r => S3LcpFidelity.IsConfig(r) && Size(r) == Explicit, $"the explicit setting on {bucket}");

        // The same rules, with the header omitted: the stored value must fall back to the default.
        put = await S3Fidelity.PutLifecycle(s3, bucket, Rules());
        Ensure(
            put.TransitionDefaultMinimumObjectSize?.Value == Default,
            $"a PUT omitting the header after an explicit {Explicit} answered "
            + $"{Py.Repr(put.TransitionDefaultMinimumObjectSize?.Value)}, expected the default {Py.Repr(Default)}");
        var read = await S3LcpFidelity.SettledLifecycle(s3, bucket, r => S3LcpFidelity.IsConfig(r) && Size(r) == Default, $"the reverted setting on {bucket}");
        Ensure(
            Size(read) == Default,
            $"GET reports {Py.Repr(Size(read))} after the header-less PUT, expected {Py.Repr(Default)}");
        Ensure(
            S3LcpFidelity.RuleIds(read).SequenceEqual(["cold"]),
            $"the rule set must be the re-put one; GET returned {Py.Repr(S3LcpFidelity.Rules(read))}");
    }

    /// <summary><c>_RULES</c>.</summary>
    private static LifecycleRule[] Rules() => [S3Fidelity.TransitionRule("cold", "cold/", [(30, "STANDARD_IA")])];

    private static string? Size(object? read) =>
        (string?)(read as Dictionary<string, object?>)?.GetValueOrDefault("TransitionDefaultMinimumObjectSize");
}
