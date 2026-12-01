// Translated from behavioral/s3/check_s3_lcp_cli_exit_status_classifies_buckets_with_and_without_a_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-cli-exit-status-classifies-buckets-with-and-without-a-policy</summary>
/// <remarks>
/// <c>aws s3api get-bucket-lifecycle-configuration</c> is this GetBucketLifecycleConfiguration: the
/// CLI exits 0 printing the body, and 254 for a service error, printing
/// <c>An error occurred (&lt;Code&gt;) when calling the GetBucketLifecycleConfiguration operation: &lt;Message&gt;</c>.
/// The refusal is read off the wire (the .NET SDK answers a missing configuration as an empty one).
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpCliExitStatusClassifiesBucketsWithAndWithoutAPolicy
{
    /// <summary>
    /// <c>aws s3api get-bucket-lifecycle-configuration</c> exits 0 printing the rules for a bucket with
    /// a lifecycle policy, and exits 254 naming NoSuchLifecycleConfiguration for a bucket without one.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-cli-exit-status-classifies-buckets-with-and-without-a-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var withPolicy = await S3LcpFidelity.MakeBucket(ctx);
        var without = await S3LcpFidelity.MakeBucket(ctx);
        await S3Fidelity.PutLifecycle(s3, withPolicy, S3LcpFidelity.Expiring("keep-90", null, 90));
        await S3LcpFidelity.SettledLifecycle(s3, withPolicy, r => S3LcpFidelity.RuleIds(r).SequenceEqual(["keep-90"]), $"the configuration on {withPolicy}");

        var yes = await Cli(ctx, withPolicy);
        Ensure(yes.ReturnCode == 0, $"the CLI exited {yes.ReturnCode} for a bucket with a policy: {Py.Repr(yes.Stderr)}");
        Ensure(
            S3LcpFidelity.RuleIds(yes.Body).SequenceEqual(["keep-90"]),
            $"the CLI printed rules {Py.Repr(S3LcpFidelity.IsConfig(yes.Body) ? S3LcpFidelity.Rules(yes.Body) : null)}");

        var no = await Cli(ctx, without);
        Ensure(
            no.ReturnCode == 254,
            $"the CLI exited {no.ReturnCode} for a bucket with no policy, expected 254 (a service error): {Py.Repr(no.Stderr)}");
        Ensure(no.Stderr.Contains("NoSuchLifecycleConfiguration", StringComparison.Ordinal), $"the CLI's error does not name NoSuchLifecycleConfiguration: {Py.Repr(no.Stderr)}");
    }

    /// <summary>The CLI's exit status, the body it prints, and its stderr.</summary>
    private static async Task<(int ReturnCode, object? Body, string Stderr)> Cli(FidelityContext ctx, string bucket)
    {
        var (status, code, message) = await S3Fidelity.Raw(ctx, "GET", $"{bucket}?lifecycle");
        if (status >= 300)
        {
            return (254, null, $"\nAn error occurred ({code}) when calling the GetBucketLifecycleConfiguration operation: {message}\n");
        }

        return (0, await S3LcpFidelity.Lifecycle(ctx.S3, bucket), string.Empty);
    }
}
