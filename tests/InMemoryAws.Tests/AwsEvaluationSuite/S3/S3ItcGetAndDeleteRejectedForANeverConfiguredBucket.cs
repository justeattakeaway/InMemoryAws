// Translated from behavioral/s3/check_s3_itc_get_and_delete_rejected_for_a_never_configured_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-get-and-delete-rejected-for-a-never-configured-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcGetAndDeleteRejectedForANeverConfiguredBucket
{
    /// <summary>
    /// Get/Delete by an arbitrary Id on a bucket that has never stored any configuration are
    /// NoSuchConfiguration/404, same as probing an unknown Id among existing ones, and the failed
    /// probes leave the per-bucket store able to accept and list a real Put right after.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-get-and-delete-rejected-for-a-never-configured-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bare = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-clin-");
        var probes = new (string Label, Func<Task<AwsError>> Fn)[]
        {
            // The .NET SDK answers GetBucketIntelligentTieringConfiguration's 404 as an empty success; the refusal is read off the wire.
            ("Get", () => S3Fidelity.TieringGetError(ctx, bare, "probe")),
            ("Delete", () => S3Fidelity.Error(() => S3Fidelity.DeleteTiering(s3, bare, "probe"), "the call succeeded; real AWS rejects it, so there is no error code")),
        };
        foreach (var (label, fn) in probes)
        {
            var error = await fn();
            var seen = (error.Code, (int)error.StatusCode, error.Message);
            Ensure(
                seen == ("NoSuchConfiguration", 404, "The specified configuration does not exist."),
                $"{label} by an arbitrary Id on a never-configured bucket must be NoSuchConfiguration/404 " +
                $"'The specified configuration does not exist.'; got {Py.Repr(seen)}");
        }

        var conf = S3Fidelity.Tiering("MyIntelligentTieringConfig", "Enabled", S3Fidelity.TieringPrefixFilter("documents/"), (90, "ARCHIVE_ACCESS"));
        await S3Fidelity.PutTiering(s3, bare, conf);
        var entries = S3Fidelity.Boto(await S3Fidelity.ListTieringPage(s3, bare)).GetValueOrDefault("IntelligentTieringConfigurationList") as List<object?> ?? [];
        var ids = entries.Select(e => ((Dictionary<string, object?>)e!)["Id"]).ToList();
        Ensure(
            Py.Equal(ids, new List<object?> { "MyIntelligentTieringConfig" }),
            $"a Put right after the failed probes must still list; got {Py.Repr(entries)}");
        var got = S3Fidelity.Boto(await S3Fidelity.GetTiering(s3, bare, "MyIntelligentTieringConfig"));
        Ensure(
            Py.Equal(got, S3Fidelity.Boto(conf)),
            $"the Put right after the failed probes must read back exactly what was stored; got {Py.Repr(got)}");
    }
}
