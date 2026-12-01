// Translated from behavioral/s3/check_recreated_bucket_name_carries_nothing_from_the_deleted_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.recreated-bucket-name-carries-nothing-from-the-deleted-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class RecreatedBucketNameCarriesNothingFromTheDeletedBucket
{
    private const string Key = "ledger/entry.txt";
    private static readonly byte[] Body = "first generation of this bucket\n"u8.ToArray();

    /// <summary>
    /// A deleted bucket's objects, versions, tags and versioning are gone for good: the bucket is
    /// unreadable after DeleteBucket, and a new bucket under the same name starts empty and unconfigured.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/delete-bucket.html
    /// </summary>
    [Test]
    [DisplayName("s3.recreated-bucket-name-carries-nothing-from-the-deleted-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-perm-");
        await Create(ctx, s3, bucket);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "generation", Value = "one" }] });
        var first = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(Body) })).VersionId;
        var second = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream([.. Body, .. "amended\n"u8.ToArray()]) })).VersionId;
        using (var response = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = first }))
        {
            var read = await S3Fidelity.ReadBody(response);
            Ensure(read.SequenceEqual(Body), $"the first version read back {Py.Repr(read)}, expected {Py.Repr(Body)}");
        }

        var versions = (await VersionEntries(s3, bucket)).Select(e => e.VersionId).Order(StringComparer.Ordinal).ToList();
        Ensure(
            versions.SequenceEqual(new[] { first, second }.Order(StringComparer.Ordinal)),
            $"the bucket lists {versions.Count} version(s), expected the 2 written");
        var writtenTags = (await s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket })).TagSet;
        Ensure(
            S3Fidelity.TagsAre(writtenTags, ("generation", "one")),
            $"the first bucket's tag set read back {S3Fidelity.TagRepr(writtenTags)}, expected generation=one");
        var enabled = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(enabled == "Enabled", $"the first bucket reports versioning {Py.Repr(enabled)}, expected 'Enabled'");

        await Purge(s3, bucket);
        var gone = await AwaitBucketGone(ctx, s3, bucket);
        Ensure(gone == ("404", 404), $"HeadBucket on the deleted bucket answered ({Py.Repr(gone.Code)}, {gone.Status})");

        await Create(ctx, s3, bucket);
        var entries = await VersionEntries(s3, bucket);
        Ensure(entries.Count == 0, $"the re-created bucket lists {entries.Count} entry(ies) from before");
        var old = await S3Fidelity.ErrorPair(
            () => s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = first }),
            "the call was expected to be refused but succeeded");
        Ensure(old == ("NoSuchVersion", "The specified version does not exist."), $"reading a version of the deleted bucket answered {S3Fidelity.Repr(old)}");
        var tagging = await S3Fidelity.ErrorPair(
            () => s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket }),
            "the call was expected to be refused but succeeded");
        Ensure(tagging == ("NoSuchTagSet", "The TagSet does not exist"), $"GetBucketTagging on the re-created bucket answered {S3Fidelity.Repr(tagging)}");
        var status = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(status is null, $"the re-created bucket reports versioning {Py.Repr(status)}, expected none");
    }

    /// <summary><c>_create(ctx, s3, bucket)</c>: CreateBucket, waiting out OperationAborted while a just-deleted name is released.</summary>
    private static async Task Create(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        var clock = FidelityTime.StartNew();
        var deadline = Math.Max(30.0, Math.Min(120.0, ctx.TimeLeftSeconds / 4));
        var delay = 1.0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket)));
            if (error is null)
            {
                return;
            }

            if (error.Code != "OperationAborted" || clock.Elapsed.TotalSeconds > deadline)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw Fail("CreateBucket still answered OperationAborted after 10 attempts");
    }

    /// <summary><c>_purge(s3, bucket)</c>: delete every version and delete marker in the bucket, then the bucket itself.</summary>
    private static async Task Purge(IAmazonS3 s3, string bucket)
    {
        foreach (var (key, versionId) in await VersionEntries(s3, bucket))
        {
            await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, VersionId = versionId });
        }

        await s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = bucket });
    }

    /// <summary><c>_await_bucket_gone(ctx, s3, bucket)</c>: polls HeadBucket until the deleted bucket answers 404; returns (code, HTTP status).</summary>
    private static async Task<(string Code, int Status)> AwaitBucketGone(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        var clock = FidelityTime.StartNew();
        var deadline = Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds / 3));
        while (true)
        {
            var error = await FidelityContext.CaptureError(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }));
            if (error is not null)
            {
                return (S3Fidelity.HeadError(error).Code, (int)error.StatusCode);
            }

            Ensure(clock.Elapsed.TotalSeconds <= deadline, "HeadBucket still answers 200 for the deleted bucket");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary><c>_version_entries(s3, bucket)</c>: (Key, VersionId) of every version and delete marker.</summary>
    private static async Task<List<(string Key, string VersionId)>> VersionEntries(IAmazonS3 s3, string bucket)
    {
        var entries = new List<(string Key, string VersionId)>();
        var request = new ListVersionsRequest { BucketName = bucket };
        while (true)
        {
            var page = await s3.ListVersionsAsync(request);
            entries.AddRange((page.Versions ?? []).Select(v => (v.Key, v.VersionId)));
            if (page.IsTruncated != true)
            {
                return entries;
            }

            request.KeyMarker = page.NextKeyMarker;
            request.VersionIdMarker = page.NextVersionIdMarker;
        }
    }
}
