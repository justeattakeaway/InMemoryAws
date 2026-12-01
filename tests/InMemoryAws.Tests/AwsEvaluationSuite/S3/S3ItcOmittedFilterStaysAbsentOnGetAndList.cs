// Translated from behavioral/s3/check_s3_itc_omitted_filter_stays_absent_on_get_and_list.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-omitted-filter-stays-absent-on-get-and-list</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcOmittedFilterStaysAbsentOnGetAndList
{
    /// <summary>
    /// A configuration stored with no Filter reads back with the Filter key ABSENT, on Get and on List.
    /// An omission must stay an omission: an emulator that fills in an empty `Filter` (or
    /// `Prefix: ""`, which real AWS refuses on input) has changed the document while looking correct.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-omitted-filter-stays-absent-on-get-and-list")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-nof-");
        var cfg = S3Fidelity.Tiering("whole-bucket", "Enabled", null, (90, "ARCHIVE_ACCESS"));
        var want = S3Fidelity.Boto(cfg);
        await S3Fidelity.PutTiering(s3, bucket, cfg);
        var got = S3Fidelity.Boto(await S3Fidelity.GetTiering(s3, bucket, "whole-bucket"));
        Ensure(!got.ContainsKey("Filter"), $"no Filter was sent, so none may be reported; Get returned {Py.Repr(got)}");
        Ensure(Py.Equal(got, want), $"the filterless document must read back verbatim {Py.Repr(want)}; got {Py.Repr(got)}");
        var entries = ((await S3Fidelity.ListTieringPage(s3, bucket)).IntelligentTieringConfigurationList ?? []).Select(S3Fidelity.Boto).ToList();
        Ensure(
            entries.Count == 1 && !entries[0].ContainsKey("Filter"),
            $"the List entry must also omit Filter; List reports {Py.Repr(entries)}");
    }
}
