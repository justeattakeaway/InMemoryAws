// Translated from behavioral/s3/check_start_after_a_common_prefix_skips_the_whole_subdirectory.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.start-after-a-common-prefix-skips-the-whole-subdirectory</summary>
[Category("AwsEvaluationSuite")]
public sealed class StartAfterACommonPrefixSkipsTheWholeSubdirectory
{
    private static readonly string[] Seed = ["a/1.txt", "b/2.txt", "c/3.txt", "readme"];

    /// <summary>
    /// StartAfter='b/' resumes listing after the whole b/ subdirectory, though the key 'b/2.txt'
    /// sorts after 'b/'; StartAfter='b' still lists b/ since 'b' sorts before every key in it. A
    /// key-filter-then-group emulator wrongly reports b/ as present for StartAfter='b/'.
    /// </summary>
    [Test]
    [DisplayName("s3.start-after-a-common-prefix-skips-the-whole-subdirectory")]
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

        var before = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/", StartAfter = "b" });
        var beforePrefixes = before.CommonPrefixes ?? [];
        Ensure(beforePrefixes.SequenceEqual(["b/", "c/"]), $"StartAfter='b' sorts before every b/ key, so b/ must be listed; got {Py.Repr(beforePrefixes)}");

        var at = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/", StartAfter = "b/" });
        var atPrefixes = at.CommonPrefixes ?? [];
        Ensure(atPrefixes.SequenceEqual(["c/"]), $"StartAfter='b/' resumes after the whole b/ group; expected ['c/'], got {Py.Repr(atPrefixes)}");
        Ensure(at.StartAfter == "b/", $"the response echoes StartAfter={Py.Repr(at.StartAfter)}");
        var keys = (at.S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(keys.SequenceEqual(["readme"]), $"the root key after 'b/' is readme; got {Py.Repr(keys)}");
    }
}
