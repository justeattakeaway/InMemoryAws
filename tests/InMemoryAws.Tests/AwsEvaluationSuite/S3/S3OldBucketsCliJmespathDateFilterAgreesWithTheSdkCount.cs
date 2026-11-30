// Translated from behavioral/s3/check_s3_old_buckets_cli_jmespath_date_filter_agrees_with_the_sdk_count.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-cli-jmespath-date-filter-agrees-with-the-sdk-count</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsCliJmespathDateFilterAgreesWithTheSdkCount
{
    /// <summary>
    /// The CLI's JMESPath string comparison on CreationDate counts the same buckets as the SDK's
    /// datetime comparison, for a past cutoff (none of ours) and a future one (all of ours).
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-cli-jmespath-date-filter-agrees-with-the-sdk-count")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var tok = FidelityContext.UniqueName("sim2real-scn-oldb-cli-");
        var region = Regional(ctx);
        var made = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            made.Add(await NewBucket(ctx, $"{tok}-{i}", region, exact: true));
        }

        var east = ctx.S3Client("us-east-1");
        await Poll(async () => (await ListAll(east, tok)).Count, n => n == 3, timeoutS: 60.0, description: "the three buckets list");

        // `aws s3api list-buckets --region us-east-1 [--prefix <tok>] --query
        // "length(Buckets[?CreationDate < '<stamp>'])" --output text` is this ListBuckets through
        // us-east-1, CreationDate rendered as the CLI renders it and compared as a string. The CLI
        // paginates list-buckets itself, so every page is read.
        async Task<int> CliCount(DateTime cutoff, string? prefix = null)
        {
            var stamp = cutoff.ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'", CultureInfo.InvariantCulture);
            var buckets = prefix is null ? await ListAll(east) : await ListAll(east, prefix);
            return buckets.Count(b => string.CompareOrdinal(Rendered(b), stamp) < 0);
        }

        var now = FidelityTime.UtcNow.UtcDateTime;
        DateTime past = now.AddDays(-1), future = now.AddDays(1);
        Ensure(await CliCount(past, tok) == 0, "none of three fresh buckets may count as older than a day");
        var nFuture = await CliCount(future, tok);
        Ensure(nFuture == made.Count, $"a cutoff a day ahead must count all {made.Count} buckets; got {nFuture}");

        var cliAll = await CliCount(past);
        var sdkAll = (await ListAll(east)).Count(b => S3Fidelity.Utc(b.CreationDate) < past);
        Ensure(
            cliAll == sdkAll,
            "the CLI string comparison and the SDK datetime comparison must agree on the account-wide old "
            + $"count at one cutoff: CLI {cliAll}, SDK {sdkAll}");
    }

    /// <summary>CreationDate as the CLI prints a timestamp: ISO 8601 with a "+00:00" offset.</summary>
    private static string Rendered(S3Bucket bucket) =>
        S3Fidelity.Utc(bucket.CreationDate).ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'", CultureInfo.InvariantCulture);
}
