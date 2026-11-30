// Translated from behavioral/s3/check_mbes_cli_jmespath_purge_matches_the_sdk_purge.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-cli-jmespath-purge-matches-the-sdk-purge</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesCliJmespathPurgeMatchesTheSdkPurge
{
    /// <summary>
    /// The CLI's `aws s3api list-object-versions --query` / `delete-objects` round trip, an independent client path from the SDK.
    ///
    /// Its JMESPath must flatten a mixed version-and-marker history into the SDK's exact pairs, purge
    /// them in one Quiet call, and give an empty result once the same query runs again on the emptied bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-cli-jmespath-purge-matches-the-sdk-purge")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "analytics");
        var service = Service(bucket);
        string k1 = $"{service}-file1.txt", k2 = $"{service}-file2.txt";
        await Put(s3, bucket, k1, File1);
        await Put(s3, bucket, k1, File2);
        await Put(s3, bucket, k2, File1);
        await s3.DeleteObjectAsync(bucket, k2);
        var sdkPairs = (await Entries(s3, bucket)).Select(e => (e.Key, e.VersionId)).OrderBy(p => p.Key, StringComparer.Ordinal).ThenBy(p => p.VersionId, StringComparer.Ordinal).ToList();
        Ensure(sdkPairs.Count == 4, $"the history must hold four entries; got {Py.Repr(sdkPairs)}");

        // `aws s3api list-object-versions --query "{Objects: [Versions,DeleteMarkers][][].{Key:Key,VersionId:VersionId}}"`
        // is one ListObjectVersions, its versions and markers flattened into (Key, VersionId) objects.
        var doc = await CliQuery(s3, bucket);
        var cliPairs = doc.Select(o => (o.Key, o.VersionId)).OrderBy(p => p.Key, StringComparer.Ordinal).ThenBy(p => p.VersionId, StringComparer.Ordinal).ToList();
        Ensure(cliPairs.SequenceEqual(sdkPairs), $"the CLI query must yield the SDK's pairs {Py.Repr(sdkPairs)}; got {Py.Repr(cliPairs)}");

        // `aws s3api delete-objects --delete '{"Objects": [...], "Quiet": true}'`.
        await s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = doc, Quiet = true });
        Ensure((await Entries(s3, bucket)).Count == 0, "one CLI delete-objects round must purge the history");

        var again = await CliQuery(s3, bucket);
        Ensure(again.Count == 0, $"on an emptied bucket the query must give the loop its zero-count exit; got {Py.Repr(again.Select(o => (o.Key, o.VersionId)).ToList())}");
    }

    private static async Task<List<KeyVersion>> CliQuery(IAmazonS3 s3, string bucket)
    {
        var listed = (await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket })).Versions ?? [];
        return
        [
            .. listed.Where(v => v.IsDeleteMarker != true).Concat(listed.Where(v => v.IsDeleteMarker == true))
                .Select(v => new KeyVersion { Key = v.Key, VersionId = v.VersionId }),
        ];
    }
}
