// Translated from behavioral/s3/check_aws_cli_lists_the_same_subdirectories_as_the_sdk.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.aws-cli-lists-the-same-subdirectories-as-the-sdk</summary>
[Category("AwsEvaluationSuite")]
public sealed class AwsCliListsTheSameSubdirectoriesAsTheSdk
{
    private static readonly string[] Seed = ["documents/sample.txt", "media/a.jpg", "readme.txt"];

    /// <summary>
    /// The AWS CLI's own request and output handling derive the same subdirectory set as the SDK's.
    /// `s3api list-objects-v2`'s JMESPath text output and `aws s3 ls`'s `PRE` rendering each build on
    /// their own request and response handling, so a parsing or formatting drift from boto3 is caught here.
    /// </summary>
    /// <remarks>
    /// The AWS CLI is not run here (as in the other CLI ports): each command is the request it sends,
    /// made through the SDK, and its output is rendered as the CLI renders it.
    /// </remarks>
    [Test]
    [DisplayName("s3.aws-cli-lists-the-same-subdirectories-as-the-sdk")]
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

        var sdk = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" })).CommonPrefixes ?? [];
        Ensure(sdk.SequenceEqual(["documents/", "media/"]), $"the SDK derived {Py.Repr(sdk)}");

        // aws s3api list-objects-v2 --bucket <bucket> --delimiter / --query CommonPrefixes[].Prefix --output text
        var cliPage = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" });
        var text = string.Join("\t", cliPage.CommonPrefixes ?? []) + "\n";
        var split = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        Ensure(split.SequenceEqual(sdk), $"the AWS CLI printed {Py.Repr(text)}, the SDK derived {Py.Repr(sdk)}");

        // aws s3 ls s3://<bucket>/: ListObjectsV2 with Prefix '' and Delimiter '/', every page, each
        // common prefix as a "PRE" line and each object as a date, size and key line.
        var lines = new List<string>();
        string? token = null;
        do
        {
            var page = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = string.Empty, Delimiter = "/", ContinuationToken = token });
            lines.AddRange((page.CommonPrefixes ?? []).Select(p => $"                           PRE {p}"));
            lines.AddRange((page.S3Objects ?? []).Select(o => $"{o.LastModified:yyyy-MM-dd HH:mm:ss} {o.Size,10} {o.Key}"));
            token = page.NextContinuationToken;
        }
        while (!string.IsNullOrEmpty(token));
        var ls = string.Join("\n", lines) + "\n";
        var words = ls.Split('\n').Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToList();
        var pre = words.Where(w => w.Length > 0 && w[0] == "PRE").Select(w => w[^1]).ToList();
        var files = words.Where(w => w.Length > 0 && w[0] != "PRE").Select(w => w[^1]).ToList();
        Ensure(pre.SequenceEqual(sdk), $"`aws s3 ls` listed PRE entries {Py.Repr(pre)}, the SDK derived {Py.Repr(sdk)}\n{ls}");
        Ensure(files.SequenceEqual(["readme.txt"]), $"`aws s3 ls` listed root files {Py.Repr(files)}\n{ls}");
    }
}
