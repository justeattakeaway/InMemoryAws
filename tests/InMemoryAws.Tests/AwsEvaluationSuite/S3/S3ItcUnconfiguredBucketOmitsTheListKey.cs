// Translated from behavioral/s3/check_s3_itc_unconfigured_bucket_omits_the_list_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-unconfigured-bucket-omits-the-list-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcUnconfiguredBucketOmitsTheListKey
{
    /// <summary>
    /// A bucket with no configuration lists with the IntelligentTieringConfigurationList key ABSENT,
    /// not an empty list, and the call answers 200 rather than a NoSuch* refusal. A configured sibling
    /// is the control.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-unconfigured-bucket-omits-the-list-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        const string check = "s3-itc-unconfigured-bucket-omits-the-list-key";
        var bare = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real-check", check, "sim2real-scn-itc-bare-");
        var configured = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real-check", check, "sim2real-scn-itc-conf-");
        await S3Fidelity.PutTiering(s3, configured, S3Fidelity.Tiering("on", "Enabled", null, (90, "ARCHIVE_ACCESS")));
        var ctrl = await S3Fidelity.ListTieringPage(s3, configured);
        var ids = (ctrl.IntelligentTieringConfigurationList ?? []).Select(c => c.IntelligentTieringId).ToList();
        Ensure(ids.SequenceEqual(["on"]), $"the configured control must list its one configuration; got {Py.Repr(S3Fidelity.Boto(ctrl))}");
        var page = S3Fidelity.Boto(await S3Fidelity.ListTieringPage(s3, bare));
        Ensure(
            Py.Equal(page, S3Fidelity.Dict(("IsTruncated", false))),
            $"an unconfigured bucket must answer exactly {{'IsTruncated': False}} with the list key absent; got {Py.Repr(page)}");
    }
}
