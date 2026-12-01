// Translated from behavioral/s3/check_s3_itc_cli_lexical_bucket_number_query_keeps_only_names_with_a_digit_after_the_stem.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-cli-lexical-bucket-number-query-keeps-only-names-with-a-digit-after-the-stem</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcCliLexicalBucketNumberQueryKeepsOnlyNamesWithADigitAfterTheStem
{
    /// <summary>
    /// A list-buckets JMESPath lexical range (>= 'bucket0', < 'bucket:') keeps bucket1, bucket2 and
    /// bucket9z in name order and drops bucketlogs and bucket-old: it checks one character only.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-cli-lexical-bucket-number-query-keeps-only-names-with-a-digit-after-the-stem")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var baseName = FidelityContext.UniqueName("sim2real-scn-itc-lex-");
        foreach (var suffix in new[] { "bucket1", "bucket2", "bucketlogs", "bucket-old", "bucket9z" })
        {
            await S3Fidelity.CreateNamedBucket(ctx, $"{baseName}-{suffix}");
        }

        var listed = await S3Fidelity.Poll(ctx, () => S3CoreFidelity.ListBucketNames(s3, baseName + "-"), got => got.Count >= 5);
        Ensure(
            listed.Count >= 5,
            $"ListBuckets shows the five buckets under {Py.Repr(baseName)} not met within 60.0s. Last result: {Py.Repr(listed)}");

        var stem = $"{baseName}-bucket";
        // `aws s3api list-buckets --prefix <base>- --query "sort_by(Buckets[?starts_with(Name, '<stem>') &&
        // Name >= '<stem>0' && Name < '<stem>:'], &Name)[].Name" --output json` is this ListBuckets, its names
        // filtered and sorted as the JMESPath expression does: jmespath compares strings by code point.
        // Dropped: that the CLI exits 0, which tests the CLI rather than the service.
        var got = (await S3CoreFidelity.ListBucketNames(s3, baseName + "-"))
            .Where(n => n.StartsWith(stem, StringComparison.Ordinal)
                && string.CompareOrdinal(n, stem + "0") >= 0
                && string.CompareOrdinal(n, stem + ":") < 0)
            .Order(StringComparer.Ordinal)
            .ToList();
        List<string> want = [$"{stem}1", $"{stem}2", $"{stem}9z"];
        Ensure(got.SequenceEqual(want), $"the lexical range must keep exactly {Py.Repr(want)} in name order; got {Py.Repr(got)}");
    }
}
