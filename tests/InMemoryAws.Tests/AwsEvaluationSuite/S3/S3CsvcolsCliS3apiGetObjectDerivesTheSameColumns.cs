// Translated from behavioral/s3/check_s3_csvcols_cli_s3api_get_object_derives_the_same_columns.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-cli-s3api-get-object-derives-the-same-columns</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsCliS3apiGetObjectDerivesTheSameColumns
{
    /// <summary>
    /// `aws s3api get-object` to a file downloads bytes that derive the same answer the SDK would.
    ///
    /// Wire grades what boto3 sends and receives; the CLI is an independent front end with its own
    /// streaming writer, so an emulator can serve boto3 correctly and still break the CLI's download path.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-cli-s3api-get-object-derives-the-same-columns")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, put) = await Carve(ctx);
        // `aws s3api get-object --region <region> --bucket <bucket> --key products.csv <file>`: one
        // GetObject, its body written to the file and the rest of its response printed as JSON.
        var (body, meta) = await GetBytes(s3, bucket, SeedKey);
        Ensure(body.AsSpan().SequenceEqual(SeedBytes), $"the CLI download must equal the stored bytes; got {Py.Repr(body[..Math.Min(120, body.Length)])}");
        Ensure(
            meta.VersionId == put!.VersionId,
            $"the CLI's printed metadata names the current version {Py.Repr(put.VersionId)}; got {Py.Repr(meta.VersionId)}");
        var got = Derive(body);
        Ensure(
            got.Answers(Unique, Duplicate),
            $"the CLI-downloaded bytes must derive unique={Py.Repr(Unique)} duplicate={Py.Repr(Duplicate)}; derived {got}");
    }
}
