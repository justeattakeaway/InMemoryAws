// Translated from behavioral/s3/check_restore_status_in_listings_follows_the_restored_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-status-in-listings-follows-the-restored-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreStatusInListingsFollowsTheRestoredVersion
{
    private const string Check = "restore-status-in-listings-follows-the-restored-version";

    /// <summary>
    /// RestoreObject on one noncurrent GLACIER version puts RestoreStatus on that version alone,
    /// and ListObjectVersions shows it only when OptionalObjectAttributes asks for it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_RestoreObject.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_ListObjectVersions.html
    /// </summary>
    [Test]
    [DisplayName("s3.restore-status-in-listings-follows-the-restored-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rstlist-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);

        const string prefix = "ledger/";
        const string archivedKey = prefix + "archive.dat";
        const string plainKey = prefix + "plain.dat";
        var older = (await S3Fidelity.PutArchived(s3, bucket, archivedKey, "first archived generation"u8.ToArray())).VersionId;
        var newer = (await S3Fidelity.PutArchived(s3, bucket, archivedKey, "second archived generation"u8.ToArray())).VersionId;
        var plain = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = plainKey, InputStream = new MemoryStream("standard bytes"u8.ToArray()) })).VersionId;

        var before = await WaitFor(
            async () => await Versions(s3, bucket, prefix, asked: true) is { Count: 3 } v ? v : null,
            "all three versions in ListObjectVersions");
        var flaggedBefore = before.Values.Where(e => e.RestoreStatus is not null).Select(e => e.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(flaggedBefore.Count == 0, $"versions never restored already carry RestoreStatus: {Py.Repr(flaggedBefore)}");
        Ensure(before[older].StorageClass?.Value == "GLACIER", $"the older version lists storage class {Py.Repr(before[older].StorageClass?.Value)}, not GLACIER");

        var resp = await s3.RestoreObjectAsync(new RestoreObjectRequest { BucketName = bucket, Key = archivedKey, VersionId = older, Days = 1, Tier = GlacierJobTier.Standard });
        Ensure((int)resp.HttpStatusCode == 202, $"RestoreObject on a never-restored version answered HTTP {(int)resp.HttpStatusCode}, not 202");

        // HeadObject and the listing are read in turn until both report the same restore state, so a
        // restore that completes between two reads is read again rather than graded mid-transition.
        var clock = FidelityTime.StartNew();
        Dictionary<string, S3ObjectVersion> listed;
        RestoreStatus? restoreStatus;
        while (true)
        {
            var headRestore = await RestoreOf(s3, bucket, archivedKey, older);
            listed = await Versions(s3, bucket, prefix, asked: true);
            restoreStatus = listed.GetValueOrDefault(older)?.RestoreStatus;
            if (!string.IsNullOrEmpty(headRestore) && restoreStatus is not null
                && restoreStatus.IsRestoreInProgress == headRestore.Contains("ongoing-request=\"true\"", StringComparison.Ordinal))
            {
                break;
            }

            Ensure(
                clock.Elapsed.TotalSeconds <= 60.0,
                $"HeadObject Restore {Py.Repr(headRestore)} and the listed RestoreStatus {StatusRepr(restoreStatus)} did not report the same restore state within 60s");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(restoreStatus.IsRestoreInProgress is not null, "IsRestoreInProgress is NoneType, not a boolean");
        var inProgress = restoreStatus.IsRestoreInProgress.Value;
        Ensure(
            (restoreStatus.RestoreExpiryDate is not null) == !inProgress,
            $"RestoreExpiryDate presence disagrees with IsRestoreInProgress={Py.Repr(inProgress)}: {StatusRepr(restoreStatus)}");
        Ensure(listed[newer].RestoreStatus is null, $"the current version, which was never restored, lists {StatusRepr(listed[newer].RestoreStatus)}");
        Ensure(listed[plain].RestoreStatus is null, $"the STANDARD object lists RestoreStatus {StatusRepr(listed[plain].RestoreStatus)}");

        var unasked = await Versions(s3, bucket, prefix, asked: false);
        var flaggedUnasked = unasked.Values.Where(e => e.RestoreStatus is not null).Select(e => e.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(flaggedUnasked.Count == 0, $"a listing without OptionalObjectAttributes still carries RestoreStatus: {Py.Repr(flaggedUnasked)}");

        var current = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = prefix, OptionalObjectAttributes = ["RestoreStatus"] })).S3Objects ?? [];
        var byKey = current.ToDictionary(o => o.Key);
        var keys = byKey.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(keys.SequenceEqual([archivedKey, plainKey]), $"ListObjectsV2 returned keys {Py.Repr(keys)}");
        Ensure(
            byKey[archivedKey].RestoreStatus is null,
            $"ListObjectsV2 shows the current, unrestored version with RestoreStatus {StatusRepr(byKey[archivedKey].RestoreStatus)}");

        var (currentHead, currentHeaders) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = archivedKey }));
        Ensure(
            currentHead.VersionId == newer && !currentHeaders.ContainsKey("x-amz-restore"),
            $"HeadObject on the key reads a restore of {Py.Repr(currentHeaders.GetValueOrDefault("x-amz-restore"))} on version id of length {currentHead.VersionId?.Length}");
    }

    /// <summary><c>_versions(s3, bucket, prefix, **extra)</c>: version id to its ListObjectVersions entry, across every page.</summary>
    private static async Task<Dictionary<string, S3ObjectVersion>> Versions(AmazonS3Client s3, string bucket, string prefix, bool asked)
    {
        var found = new Dictionary<string, S3ObjectVersion>(StringComparer.Ordinal);
        var request = new ListVersionsRequest { BucketName = bucket, Prefix = prefix };
        if (asked)
        {
            request.OptionalObjectAttributes = ["RestoreStatus"];
        }

        while (true)
        {
            var page = await s3.ListVersionsAsync(request);
            foreach (var entry in page.Versions ?? [])
            {
                if (!entry.IsDeleteMarker.GetValueOrDefault())
                {
                    found[entry.VersionId] = entry;
                }
            }

            if (page.IsTruncated != true)
            {
                return found;
            }

            request.KeyMarker = page.NextKeyMarker;
            request.VersionIdMarker = page.NextVersionIdMarker;
        }
    }

    /// <summary><c>_wait_for(read, what)</c>: <paramref name="read"/>'s value once it is non-null, within 60 s.</summary>
    private static async Task<T> WaitFor<T>(Func<Task<T?>> read, string what, double budgetS = 60.0)
        where T : class
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            if (await read() is { } value)
            {
                return value;
            }

            Ensure(clock.Elapsed.TotalSeconds <= budgetS, $"{what} did not appear within {budgetS:F0}s");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static async Task<string?> RestoreOf(AmazonS3Client s3, string bucket, string key, string versionId)
    {
        var (_, headers) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, VersionId = versionId }));
        return headers.GetValueOrDefault("x-amz-restore");
    }

    private static string StatusRepr(RestoreStatus? status)
    {
        if (status is null)
        {
            return "None";
        }

        var parts = new List<string>();
        if (status.IsRestoreInProgress is { } progress)
        {
            parts.Add($"'IsRestoreInProgress': {Py.Repr(progress)}");
        }

        if (status.RestoreExpiryDate is { } expiry)
        {
            parts.Add($"'RestoreExpiryDate': {Py.Repr(expiry.ToString("O", System.Globalization.CultureInfo.InvariantCulture))}");
        }

        return "{" + string.Join(", ", parts) + "}";
    }
}
