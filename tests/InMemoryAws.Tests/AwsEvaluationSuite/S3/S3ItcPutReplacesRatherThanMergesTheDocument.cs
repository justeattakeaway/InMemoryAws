// Translated from behavioral/s3/check_s3_itc_put_replaces_rather_than_merges_the_document.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-put-replaces-rather-than-merges-the-document</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcPutReplacesRatherThanMergesTheDocument
{
    /// <summary>
    /// A second Put under the same Id REPLACES the document: the old filter and tier are gone.
    /// A merge would be invisible to one envelope and change which objects archive, and when.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-put-replaces-rather-than-merges-the-document")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-rep-");
        var first = S3Fidelity.Tiering(
            "rolling",
            "Enabled",
            S3Fidelity.TieringAndFilter("documents/", ("department", "finance")),
            (90, "ARCHIVE_ACCESS"),
            (180, "DEEP_ARCHIVE_ACCESS"));
        await S3Fidelity.PutTiering(s3, bucket, first);
        Ensure(
            Py.Equal(S3Fidelity.Boto(await S3Fidelity.GetTiering(s3, bucket, "rolling")), S3Fidelity.Boto(first)),
            "the first document must read back before it is replaced");
        var second = S3Fidelity.Tiering("rolling", "Disabled", null, (400, "DEEP_ARCHIVE_ACCESS"));
        var want = S3Fidelity.Boto(second);
        await S3Fidelity.PutTiering(s3, bucket, second);
        var got = S3Fidelity.Boto(await S3Fidelity.GetTiering(s3, bucket, "rolling"));
        Ensure(Py.Equal(got, want), $"the second Put must replace the document wholesale with {Py.Repr(want)}; got {Py.Repr(got)}");
        var entries = ((await S3Fidelity.ListTieringPage(s3, bucket)).IntelligentTieringConfigurationList ?? []).Select(S3Fidelity.Boto).ToList();
        Ensure(Py.Equal(entries, new List<object?> { want }), $"one Id means one configuration; List reports {Py.Repr(entries)}");
    }
}
