// Translated from behavioral/s3/check_directory_bucket_delete_is_final_and_a_recreated_name_starts_empty.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-delete-is-final-and-a-recreated-name-starts-empty</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDeleteIsFinalAndARecreatedNameStartsEmpty
{
    /// <summary>
    /// A directory bucket names the Availability Zone ID it lives in; these are zones that serve
    /// S3 Express One Zone in each Region.
    /// </summary>
    private static readonly Dictionary<string, string> ExpressZone = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az1",
        ["eu-west-1"] = "euw1-az1",
        ["eu-central-1"] = "euc1-az1",
        ["ap-northeast-1"] = "apne1-az4",
    };

    /// <summary>
    /// The longest a re-created name is waited for: to leave and re-enter the listing, and to be
    /// served by its zonal endpoint. A target that serves it at once never waits.
    /// </summary>
    private const double SettleBoundS = 120.0;

    /// <summary>
    /// A deleted directory bucket refuses writes with NoSuchBucket, and a bucket made again under the
    /// same name starts with no objects and then stores and lists a new one.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-delete-is-final-and-a-recreated-name-starts-empty")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        Ensure(ExpressZone.TryGetValue(ctx.Region, out var zone), $"no S3 Express One Zone zone ID known for region {Py.Repr(ctx.Region)}");
        var api = ctx.S3Control;
        var name = $"{FidelityContext.UniqueName("sim2real-dbfinal-")}--{zone}--x-s3";
        const string key = "kept/first-generation.txt";
        var body = "stored before the bucket was deleted"u8.ToArray();

        await S3Fidelity.CreateDirectoryBucketRaw(api, name, zone);
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(api, name));
        var first = ctx.S3;
        await first.PutObjectAsync(new PutObjectRequest { BucketName = name, Key = key, InputStream = new MemoryStream(body) });
        ctx.OnCleanup(() => DropObject(first, name, key));
        var read = await S3Fidelity.GetBytes(first, name, key);
        Ensure(read.SequenceEqual(body), $"the object read back as {Py.Repr(read)}, expected {Py.Repr(body)}");

        await first.DeleteObjectAsync(name, key);
        await api.DeleteBucketAsync(name);

        var (writeCode, writeMessage) = await S3Fidelity.ClientError(
            () => ctx.S3.PutObjectAsync(new PutObjectRequest { BucketName = name, Key = key, InputStream = new MemoryStream(body) }),
            "expected a refusal, but the call succeeded");
        Ensure(writeCode == "NoSuchBucket", $"a write to the deleted bucket answered code {Py.Repr(writeCode)}");
        Ensure(writeMessage == "The specified bucket does not exist.", $"a write to the deleted bucket answered message {Py.Repr(writeMessage)}");

        // The name is taken again only once the deleted bucket has left the listing.
        await Until(ctx, async () => !(await S3Fidelity.DirectoryBucketNames(api)).Contains(name), "ListDirectoryBuckets stops listing the bucket");
        await S3Fidelity.CreateDirectoryBucketRaw(api, name, zone);
        await Until(ctx, async () => (await S3Fidelity.DirectoryBucketNames(api)).Contains(name), "ListDirectoryBuckets lists the re-created bucket");

        // A client that never held a session on the deleted bucket opens one on its namesake.
        var second = ctx.S3Client(fresh: true);
        ListObjectsV2Response? listing = null;

        // The zonal endpoint may take a moment to serve a bucket made again under a deleted name.
        await Until(
            ctx,
            async () =>
            {
                try
                {
                    listing = await second.ListObjectsV2Async(new ListObjectsV2Request { BucketName = name });
                }
                catch (Amazon.S3.AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchBucket")
                {
                    return false;
                }

                return true;
            },
            "the re-created bucket serves ListObjectsV2");
        Ensure(
            listing!.KeyCount == 0 && (listing.S3Objects ?? []).Count == 0,
            $"the re-created bucket listed objects {Py.Repr(S3Fidelity.SortedKeys(listing))} (KeyCount {Py.Repr(listing.KeyCount)}); expected it to start empty");
        var (missingCode, missingMessage) = await S3Fidelity.ClientError(() => second.GetObjectAsync(name, key), "expected a refusal, but the call succeeded");
        Ensure(missingCode == "NoSuchKey", $"reading the deleted bucket's key answered code {Py.Repr(missingCode)}");
        Ensure(missingMessage == "The specified key does not exist.", $"reading the deleted bucket's key answered message {Py.Repr(missingMessage)}");

        const string freshKey = "kept/second-generation.txt";
        var freshBody = "stored in the bucket made again under the same name"u8.ToArray();
        await second.PutObjectAsync(new PutObjectRequest { BucketName = name, Key = freshKey, InputStream = new MemoryStream(freshBody) });
        ctx.OnCleanup(() => DropObject(second, name, freshKey));
        var keys = ((await second.ListObjectsV2Async(new ListObjectsV2Request { BucketName = name })).S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(keys.SequenceEqual([freshKey]), $"after one write the re-created bucket listed {Py.Repr(keys)}, expected {Py.Repr(new[] { freshKey })}");
        var stored = await S3Fidelity.GetBytes(second, name, freshKey);
        Ensure(stored.SequenceEqual(freshBody), $"the new object read back as {Py.Repr(stored)}, expected {Py.Repr(freshBody)}");
    }

    /// <summary>Deletes through the client that wrote the key; a session on a deleted namesake would miss it.</summary>
    private static async Task DropObject(Amazon.S3.IAmazonS3 client, string name, string key)
    {
        try
        {
            await client.DeleteObjectAsync(name, key);
        }
        catch (Amazon.S3.AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchBucket")
        {
        }
    }

    private static async Task Until(FidelityContext ctx, Func<Task<bool>> predicate, string what)
    {
        var budget = Math.Min(SettleBoundS, Math.Max(10.0, (ctx.TimeLeftSeconds - 60.0) / 3));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            if (await predicate())
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"timed out after {budget:F0}s waiting until {what}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
