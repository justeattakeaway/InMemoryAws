// Translated from behavioral/s3/check_s3_cli_list_query_and_summarize_match_sdk_listing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.RegularExpressions;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-cli-list-query-and-summarize-match-sdk-listing</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CliListQueryAndSummarizeMatchSdkListing
{
    /// <summary>
    /// A JMESPath-projected `list-objects-v2` and `s3 ls --summarize` report the bytes actually
    /// written, not merely what the SDK computed from the same response.
    /// </summary>
    /// <remarks>
    /// The AWS CLI is not run here (as in the other CLI ports): each command is the requests it sends,
    /// made through the SDK, and its output is rendered as the CLI renders it.
    /// </remarks>
    [Test]
    [DisplayName("s3.s3-cli-list-query-and-summarize-match-sdk-listing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        (string, string)[] tags = [("sim2real", "behavioral")];
        var b1 = await Bucket(ctx, "sim2real-scn-cli1-", tags: tags);
        var b2 = await Bucket(ctx, "sim2real-scn-cli2-", tags: tags);
        var seedBody = Body;
        byte[] extraBody = [.. seedBody, .. seedBody];

        var written = new Dictionary<string, Dictionary<string, byte[]>>
        {
            [b1] = new() { [Dir1 + Leaf] = seedBody },
            [b2] = new() { [Dir2 + Leaf] = seedBody, [Dir2 + "extra.txt"] = extraBody },
        };
        foreach (var (bucket, keys) in written)
        {
            foreach (var (key, body) in keys)
            {
                await Put(s3, bucket, key, body);
            }
        }

        foreach (var (bucket, keys) in written)
        {
            var expectedSizes = keys.ToDictionary(k => k.Key, k => (long)k.Value.Length);
            var expectedEtags = keys.ToDictionary(k => k.Key, k => S3Fidelity.Md5ETag(k.Value));

            // aws s3api list-objects-v2 --bucket <bucket> --query Contents[].[Key,Size,ETag] --output json:
            // every page, projected.
            var triples = Triples(await ListAll(s3, bucket));
            var sdk = Triples(await ListAll(s3, bucket));
            Ensure(
                Py.Equal(triples, sdk) && triples.Count > 0,
                $"the CLI projection of {bucket} must equal the SDK listing {Py.Repr(sdk)}; got {Py.Repr(triples)}");
            var gotSizes = triples.ToDictionary(t => t.Key, t => t.Size);
            var gotEtags = triples.ToDictionary(t => t.Key, t => t.ETag);
            Ensure(
                Py.Equal(gotSizes, expectedSizes),
                $"{bucket} must list the sizes of the bytes actually written {Py.Repr(expectedSizes)}, independent of what the SDK echoed; got {Py.Repr(gotSizes)}");
            Ensure(
                Py.Equal(gotEtags, expectedEtags),
                $"{bucket}'s ETags must be the plain MD5 of the bytes actually written {Py.Repr(expectedEtags)}, independent of what the SDK echoed; got {Py.Repr(gotEtags)}");

            var summary = await LsRecursiveSummarize(s3, bucket);
            var count = Regex.Match(summary, @"Total Objects:\s*(\d+)", RegexOptions.None, TimeSpan.FromSeconds(1));
            var size = Regex.Match(summary, @"Total Size:\s*(\d+)", RegexOptions.None, TimeSpan.FromSeconds(1));
            Ensure(count.Success && size.Success, $"`s3 ls --summarize` printed no totals: {Py.Repr(summary)}");
            var expectedTotal = (keys.Count, expectedSizes.Values.Sum());
            Ensure(
                (int.Parse(count.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), long.Parse(size.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)) == expectedTotal,
                $"{bucket}'s totals must be the {expectedTotal.Item1} object(s) and {expectedTotal.Item2} byte(s) actually written, independent of the SDK sum; the CLI printed {Py.Repr(summary)}");
        }
    }

    /// <summary>
    /// <c>aws s3 ls s3://bucket --recursive --summarize</c>: ListObjectsV2 with an empty prefix and no
    /// delimiter, every page, a date, size and key line per object, then the CLI's totals.
    /// </summary>
    private static async Task<string> LsRecursiveSummarize(Amazon.S3.IAmazonS3 s3, string bucket)
    {
        var lines = new List<string>();
        long objects = 0;
        long bytes = 0;
        string? token = null;
        do
        {
            var page = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = string.Empty, ContinuationToken = token });
            foreach (var o in page.S3Objects ?? [])
            {
                lines.Add($"{o.LastModified:yyyy-MM-dd HH:mm:ss} {o.Size,10} {o.Key}");
                objects++;
                bytes += o.Size ?? 0;
            }

            token = page.NextContinuationToken;
        }
        while (!string.IsNullOrEmpty(token));
        lines.Add(string.Empty);
        lines.Add($"Total Objects: {objects}");
        lines.Add($"   Total Size: {bytes}");
        return string.Join("\n", lines) + "\n";
    }
}
