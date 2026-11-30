// Translated from behavioral/s3/check_s3_csv_get_if_match_on_a_stale_etag_rejected_precondition_failed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-get-if-match-on-a-stale-etag-rejected-precondition-failed</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvGetIfMatchOnAStaleEtagRejectedPreconditionFailed
{
    /// <summary>
    /// If-Match is evaluated before Range: a stale ETag is refused with a bare 412, never a 206
    /// slice of the body, while the current ETag's Range answer still serves the requested slice.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-get-if-match-on-a-stale-etag-rejected-precondition-failed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-im-", tags: [("sim2real", "true")]);
        var old = (await S3CsvEstate.Seed(s3, bucket)).ETag;
        var newer = S3CsvEstate.CsvWithAmy;
        var current = (await S3CsvEstate.Seed(s3, bucket, body: newer)).ETag;
        Ensure(old != current, $"the overwrite must change the ETag; both {Py.Repr(old)}");

        var ctl = await S3CsvEstate.Read(S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.EtagToMatch = current));
        Ensure(Py.Equal(ctl, (200, newer)), $"positive control: If-Match on the current ETag must read; got {Py.Repr(ctl)}");

        var err = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.EtagToMatch = old));
        Ensure(err == Precondition, $"If-Match on a stale ETag must be {Py.Repr(Precondition)}; got {Py.Repr(err)}");

        err = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r =>
        {
            r.EtagToMatch = old;
            r.ByteRange = new ByteRange("bytes=0-4");
        }));
        Ensure(
            err == Precondition,
            $"a Range header must not bypass a stale If-Match; expected {Py.Repr(Precondition)}, got {Py.Repr(err)}");

        using var sliced = await S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r =>
        {
            r.EtagToMatch = current;
            r.ByteRange = new ByteRange("bytes=0-4");
        });
        var got = ((int)sliced.HttpStatusCode, await S3Fidelity.ReadBody(sliced), sliced.ContentRange);
        var want = (206, newer[..5], $"bytes 0-4/{newer.Length}");
        Ensure(Py.Equal(got, want), $"Range with the current ETag must still answer a 206 slice; got {Py.Repr(got)}");
    }

    private static readonly (string? Code, int Status, string? Message) Precondition =
        ("PreconditionFailed", 412, "At least one of the pre-conditions you specified did not hold");
}
