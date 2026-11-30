// Translated from behavioral/s3/check_s3_itc_list_rejected_for_a_bucket_that_does_not_exist.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-list-rejected-for-a-bucket-that-does-not-exist</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcListRejectedForABucketThatDoesNotExist
{
    /// <summary>
    /// List, Get and Put against an absent bucket answer NoSuchBucket/404, never the
    /// 200-with-no-key answer an unconfigured bucket gives; the live bucket's own list is the
    /// control that pins the difference to existence, not configuration.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-list-rejected-for-a-bucket-that-does-not-exist")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-nb-");
        Ensure(
            Py.Equal(S3Fidelity.Boto(await S3Fidelity.ListTieringPage(s3, bucket)), S3Fidelity.Dict(("IsTruncated", false))),
            "the live control bucket must list 200 with no key");
        var ghost = bucket + "-absent";
        var cfg = S3Fidelity.Tiering("x", "Enabled", null, (90, "ARCHIVE_ACCESS"));
        var expected = ("NoSuchBucket", "The specified bucket does not exist", 404);
        const string whenSucceeded = "the call succeeded; real AWS rejects it, so there is no error code";
        var calls = new (string Label, Func<Task<AwsError>> Fn)[]
        {
            ("List", () => S3Fidelity.Error(() => S3Fidelity.ListTieringPage(s3, ghost), whenSucceeded)),
            // The .NET SDK answers GetBucketIntelligentTieringConfiguration's 404 as an empty success; the refusal is read off the wire.
            ("Get", () => S3Fidelity.RawError(ctx, "GET", $"{ghost}?intelligent-tiering&id=x", whenSucceeded)),
            ("Put", () => S3Fidelity.Error(() => S3Fidelity.PutTiering(s3, ghost, cfg), whenSucceeded)),
        };
        foreach (var (label, fn) in calls)
        {
            var error = await fn();
            var got = (error.Code, error.Message, (int)error.StatusCode);
            Ensure(got == expected, $"{label} on the absent bucket {Py.Repr(ghost)} must be {Py.Repr(expected)}; got {Py.Repr(got)}");
        }
    }
}
