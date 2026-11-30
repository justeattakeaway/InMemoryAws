// Translated from behavioral/s3/check_s3_csvcols_cli_s3_cp_to_stdout_matches_sdk_bytes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-cli-s3-cp-to-stdout-matches-sdk-bytes</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsCliS3CpToStdoutMatchesSdkBytes
{
    /// <summary>
    /// `aws s3 cp s3://bucket/products.csv -` streams to stdout exactly the bytes the SDK's
    /// GetObject returns; the CLI's high-level transfer path is a different client code path.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-cli-s3-cp-to-stdout-matches-sdk-bytes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await Carve(ctx, tags: []);
        var (sdk, _) = await GetBytes(s3, bucket, SeedKey);
        Ensure(sdk.AsSpan().SequenceEqual(SeedBytes), $"positive control: the SDK download equals the stored bytes; got {Py.Repr(sdk[..Math.Min(120, sdk.Length)])}");
        // `aws s3 cp --region <region> s3://<bucket>/products.csv -`: HeadObject, then ranged GetObjects.
        var stdout = await S3Fidelity.CliDownload(s3, bucket, SeedKey);
        Ensure(
            stdout.AsSpan().SequenceEqual(sdk),
            $"aws s3 cp to stdout must stream exactly the SDK's bytes ({sdk.Length}); got {stdout.Length}: "
            + Py.Repr(stdout[..Math.Min(120, stdout.Length)]));
    }
}
