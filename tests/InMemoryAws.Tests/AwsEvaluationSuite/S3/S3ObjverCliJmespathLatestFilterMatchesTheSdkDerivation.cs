// Translated from behavioral/s3/check_s3_objver_cli_jmespath_latest_filter_matches_the_sdk_derivation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-cli-jmespath-latest-filter-matches-the-sdk-derivation</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverCliJmespathLatestFilterMatchesTheSdkDerivation
{
    /// <summary>
    /// The CLI's `--query 'Versions[?IsLatest]'`, sorting LastModified as ISO-8601 strings, derives
    /// the same latest-version answer as the SDK's datetime-typed derivation — requiring IsLatest to
    /// render as a real JSON boolean and LastModified to sort chronologically as a string.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-cli-jmespath-latest-filter-matches-the-sdk-derivation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-cli-");
        var puts = await SeedEstate(ctx, bucket);

        // `aws s3api list-object-versions --bucket <bucket> --region <region> --query "Versions[?IsLatest]"
        // --output json` is this ListObjectVersions, its versions filtered on IsLatest and LastModified
        // printed as the CLI prints a timestamp (ISO 8601, "+00:00"). Dropped: that IsLatest renders as a
        // JSON boolean, which tests the CLI's output formatter rather than the service.
        var rows = (await S3Fidelity.AllVersions(s3, bucket)).Versions
            .Where(v => v.IsLatest == true)
            .Select(v => (v.Key, v.VersionId, v.Size, LastModified: S3Fidelity.Utc(v.LastModified).ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'", CultureInfo.InvariantCulture)))
            .ToList();
        Ensure(rows.Count == 2, $"the filter must keep two rows; got {Py.Repr(rows)}");
        var stamps = rows.Select(r => r.LastModified).ToList();
        Ensure(
            stamps.All(s => s.Length > 4 && s[..4].All(char.IsAsciiDigit) && s.Contains('T', StringComparison.Ordinal)),
            $"LastModified must reach the CLI as an ISO-8601 string; got {Py.Repr(stamps)}");
        var newest = rows.OrderBy(r => r.LastModified, StringComparer.Ordinal).Last();
        var prod = rows.First(r => r.Key == ProdKey);
        var cli = (newest.Key, newest.VersionId, prod.Size, prod.VersionId);
        var sdkRows = await Latest(s3, bucket);
        var sdkNewest = sdkRows.MaxBy(v => v.LastModified)!;
        var sdkProd = sdkRows.First(v => v.Key == ProdKey);
        var sdk = (sdkNewest.Key, sdkNewest.VersionId, sdkProd.Size, sdkProd.VersionId);
        Ensure(
            cli == sdk && sdk == (ArchiveKey, puts.Archive.VersionId, (long?)ProdBody.Length, puts.Prod.VersionId),
            $"the CLI string-sort route and the SDK datetime route must derive the same answer; CLI {Py.Repr(cli)}, SDK {Py.Repr(sdk)}");
    }
}
