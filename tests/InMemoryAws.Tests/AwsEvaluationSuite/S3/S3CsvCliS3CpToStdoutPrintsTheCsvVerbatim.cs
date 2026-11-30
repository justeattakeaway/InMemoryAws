// Translated from behavioral/s3/check_s3_csv_cli_s3_cp_to_stdout_prints_the_csv_verbatim.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-cli-s3-cp-to-stdout-prints-the-csv-verbatim</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvCliS3CpToStdoutPrintsTheCsvVerbatim
{
    private const string Check = "s3-csv-cli-s3-cp-to-stdout-prints-the-csv-verbatim";

    /// <summary>
    /// `aws s3 cp s3://&lt;bucket&gt;/&lt;key&gt; -` streams exactly the stored bytes to stdout; the CLI
    /// issues HeadObject and a ranged GetObject itself, a different code path than a plain GetObject.
    /// The same command against a missing key exits non-zero naming the 404, with nothing on stdout.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-cli-s3-cp-to-stdout-prints-the-csv-verbatim")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-cli-", tags: S3CsvEstate.CheckTag(Check));
        await S3CsvEstate.Seed(s3, bucket);

        // `aws s3 cp s3://<bucket>/sample.csv - --region <region>`: HeadObject, then ranged GetObjects.
        var stdout = await S3Fidelity.CliDownload(s3, bucket, S3CsvEstate.Key);
        Ensure(stdout.AsSpan().SequenceEqual(S3CsvEstate.Csv), $"stdout must be the stored CSV exactly; got {Py.Repr(stdout)}");

        // The same command for missing.csv: its HeadObject is refused, so the CLI prints nothing and exits
        // non-zero with "An error occurred (404) when calling the HeadObject operation: Not Found".
        var error = await FidelityContext.CaptureError(() => S3Fidelity.CliDownload(s3, bucket, "missing.csv"));
        var code = error is null ? null : S3Fidelity.Botocore(error).Code;
        Ensure(
            code == "404",
            $"a missing key must fail with no output and a 404; got {(error is null ? "success" : Py.Repr(code))}");
    }
}
