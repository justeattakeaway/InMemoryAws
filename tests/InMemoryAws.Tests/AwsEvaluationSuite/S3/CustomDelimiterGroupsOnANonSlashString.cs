// Translated from behavioral/s3/check_custom_delimiter_groups_on_a_non_slash_string.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.custom-delimiter-groups-on-a-non-slash-string</summary>
[Category("AwsEvaluationSuite")]
public sealed class CustomDelimiterGroupsOnANonSlashString
{
    private static readonly string[] Seed = ["2024-01-a.log", "2024-02-b.log", "2025-01-c.log", "2026--x.log", "readme", "docs/a.txt"];

    /// <summary>
    /// A delimiter is any string: '-' and the two-character '--' each group on their own boundary.
    /// The service groups on whatever Delimiter the caller passes, not just '/'. The two-character
    /// case catches a delimiter matched as a character set rather than as a literal string.
    /// </summary>
    [Test]
    [DisplayName("s3.custom-delimiter-groups-on-a-non-slash-string")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");
        foreach (var key in Seed)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "x" });
        }

        var dash = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "-" });
        Ensure(Prefixes(dash).SequenceEqual(["2024-", "2025-", "2026-"]),
            $"Delimiter='-' should group on the first dash: ['2024-', '2025-', '2026-'], got {Py.Repr(Prefixes(dash))}");
        Ensure(Keys(dash).SequenceEqual(["docs/a.txt", "readme"]), $"keys with no '-' stay in Contents ('/' is not special here); got {Py.Repr(Keys(dash))}");

        var doubled = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "--" });
        Ensure(Prefixes(doubled).SequenceEqual(["2026--"]), $"Delimiter='--' matches only the literal two-character string; got {Py.Repr(Prefixes(doubled))}");
        Ensure(Keys(doubled).Count == Seed.Length - 1, $"every key but '2026--x.log' stays in Contents under '--'; got {Py.Repr(Keys(doubled))}");
    }

    /// <summary><c>_prefixes(resp)</c>: the CommonPrefixes of one listing page, in the order the service returned them.</summary>
    private static List<string> Prefixes(ListObjectsV2Response response) => [.. response.CommonPrefixes ?? []];

    /// <summary><c>_keys(resp)</c>: the object keys of one listing page, in the order the service returned them.</summary>
    private static List<string> Keys(ListObjectsV2Response response) => [.. (response.S3Objects ?? []).Select(o => o.Key)];
}
