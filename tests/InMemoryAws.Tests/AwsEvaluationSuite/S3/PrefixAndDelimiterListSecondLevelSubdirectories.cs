// Translated from behavioral/s3/check_prefix_and_delimiter_list_second_level_subdirectories.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.prefix-and-delimiter-list-second-level-subdirectories</summary>
[Category("AwsEvaluationSuite")]
public sealed class PrefixAndDelimiterListSecondLevelSubdirectories
{
    private static readonly (string Key, string Body)[] Seed =
    [
        ("documents/sample.txt", "Hello world!!."),
        ("documents/archive/old.txt", "older"),
        ("documents/archive/2023/q4.txt", "q4"),
        ("documents/drafts/next.txt", "draft"),
        ("documentsX/stray.txt", "shares the prefix string but not the directory"),
    ];

    /// <summary>
    /// Prefix='documents/' + Delimiter='/' rolls up only the level directly below documents/, and a
    /// bare Prefix='documents' (no trailing slash) groups the documentsX/ sibling by literal string match.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_ListObjectsV2.html
    /// </summary>
    [Test]
    [DisplayName("s3.prefix-and-delimiter-list-second-level-subdirectories")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");
        foreach (var (key, body) in Seed)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Encoding.UTF8.GetBytes(body)) });
        }

        var resp = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = "documents/", Delimiter = "/" });
        Ensure(
            Prefixes(resp).SequenceEqual(["documents/archive/", "documents/drafts/"]),
            $"the second-level subdirectories of documents/ are archive/ and drafts/; got {Py.Repr(Prefixes(resp))}");
        Ensure(
            Keys(resp).SequenceEqual(["documents/sample.txt"]),
            $"only documents/sample.txt sits directly under documents/; got {Py.Repr(Keys(resp))}");
        Ensure(resp.Prefix == "documents/", $"the response echoes Prefix={Py.Repr(resp.Prefix)}");

        // A prefix WITHOUT the trailing delimiter groups the sibling directory too: that is the literal
        // string semantics, and it is what makes the trailing slash load-bearing.
        var bare = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = "documents", Delimiter = "/" });
        Ensure(
            Prefixes(bare).SequenceEqual(["documents/", "documentsX/"]),
            $"Prefix='documents' (no slash) should roll up to ['documents/', 'documentsX/'], got {Py.Repr(Prefixes(bare))}");
    }

    /// <summary><c>_prefixes(resp)</c>: the CommonPrefixes of one listing page, in the order the service returned them.</summary>
    private static List<string> Prefixes(ListObjectsV2Response resp) => [.. resp.CommonPrefixes ?? []];

    /// <summary><c>_keys(resp)</c>: the object keys of one listing page, in the order the service returned them.</summary>
    private static List<string> Keys(ListObjectsV2Response resp) => [.. (resp.S3Objects ?? []).Select(o => o.Key)];
}
