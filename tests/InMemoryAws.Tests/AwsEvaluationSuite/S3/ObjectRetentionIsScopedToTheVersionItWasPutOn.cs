// Translated from behavioral/s3/check_object_retention_is_scoped_to_the_version_it_was_put_on.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-retention-is-scoped-to-the-version-it-was-put-on</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class ObjectRetentionIsScopedToTheVersionItWasPutOn
{
    private const string Key = "ledger/entry.json";

    /// <summary>
    /// PutObjectRetention on one version sets Mode and RetainUntilDate on that version alone: it reads
    /// back member by member there, and the newer version of the key carries no retention at all.
    /// </summary>
    [Test]
    [DisplayName("s3.object-retention-is-scoped-to-the-version-it-was-put-on")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.TaggedObjectLockBucket(ctx, "sim2real-retver-", "object-retention-is-scoped-to-the-version-it-was-put-on");

        var older = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "{\"entry\": 1}" })).VersionId;
        var newer = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "{\"entry\": 2}" })).VersionId;
        foreach (var vid in new[] { older, newer })
        {
            // A lock-enabled bucket is versioned, so each write mints a real id, never "null".
            Ensure(
                vid is not null && vid != "null" && Printable().IsMatch(vid),
                $"PutObject on a lock-enabled bucket returned a VersionId of length {vid?.Length ?? 0}, expected a minted printable id other than 'null'");
        }

        Ensure(older != newer, "two writes to a lock-enabled bucket returned the same VersionId");

        var now = S3Fidelity.WholeSeconds(ctx.Time.GetUtcNow().UtcDateTime);
        var until = now.AddDays(1);
        await s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = Key,
            VersionId = older,
            Retention = new ObjectLockRetention { Mode = ObjectLockRetentionMode.Governance, RetainUntilDate = until },
        });

        var held = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = Key, VersionId = older })).Retention;
        Ensure(held.Mode == ObjectLockRetentionMode.Governance, $"the retained version reads Mode {Py.Repr(held.Mode?.Value)}");
        Ensure(
            S3Fidelity.Utc(held.RetainUntilDate) == until,
            $"the retained version reads RetainUntilDate {held.RetainUntilDate:O}, expected {until:O}");
        var headOld = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = Key, VersionId = older });
        Ensure(
            headOld.ObjectLockMode == ObjectLockMode.Governance && S3Fidelity.Utc(headOld.ObjectLockRetainUntilDate) == until,
            $"HeadObject on the retained version reports ({Py.Repr(headOld.ObjectLockMode?.Value)}, {headOld.ObjectLockRetainUntilDate:O})");

        var want = ("NoSuchObjectLockConfiguration", "The specified object does not have a ObjectLock configuration");
        var byId = await Refusal(() => s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = Key, VersionId = newer }));
        Ensure(byId == want, $"GetObjectRetention on the newer version answered {S3Fidelity.Repr(byId)}, expected {S3Fidelity.Repr(want)}");
        var latest = await Refusal(() => s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = Key }));
        Ensure(latest == want, $"GetObjectRetention on the current version answered {S3Fidelity.Repr(latest)}");
        var headNew = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = Key, VersionId = newer });
        Ensure(string.IsNullOrEmpty(headNew.ObjectLockMode?.Value), $"the newer version picked up ObjectLockMode {Py.Repr(headNew.ObjectLockMode?.Value)}");
    }

    private static async Task<(string? Code, string? Message)> Refusal(Func<Task> call)
    {
        var error = await S3Fidelity.Error(call, "the call was expected to be refused but returned a retention");
        return (error.Code, error.Message);
    }

    [GeneratedRegex("^[!-~]+$")]
    private static partial Regex Printable();
}
