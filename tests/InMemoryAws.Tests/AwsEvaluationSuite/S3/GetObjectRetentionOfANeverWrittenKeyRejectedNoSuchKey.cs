// Translated from behavioral/s3/check_get_object_retention_of_a_never_written_key_rejected_no_such_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-object-retention-of-a-never-written-key-rejected-no-such-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetObjectRetentionOfANeverWrittenKeyRejectedNoSuchKey
{
    private const string Check = "get-object-retention-of-a-never-written-key-rejected-no-such-key";

    /// <summary>A cleanup running <paramref name="undo"/> that raises on anything but the named not-found codes.</summary>
    private static Func<Task> Teardown(Func<Task> undo, params string[] notFound) => async () =>
    {
        var error = await FidelityContext.CaptureError(undo);
        if (error is not null && !notFound.Contains(error.Code))
        {
            throw error.Exception;
        }
    };

    /// <summary>(Code, Message) of the error <paramref name="call"/> raises; a success raises.</summary>
    private static async Task<(string?, string?)> Refusal(Func<Task> call)
    {
        var error = await S3Fidelity.Error(call, "expected a refusal, but the call succeeded");
        return (error.Code, error.Message);
    }

    /// <summary>Every version and delete marker under <paramref name="prefix"/>, across all pages.</summary>
    private static async Task<List<string>> Versions(IAmazonS3 s3, string bucket, string prefix)
    {
        var (versions, markers) = await S3ObjVerEstate.AllVersions(s3, bucket, prefix);
        return [.. versions.Select(v => v.Key), .. markers.Select(m => m.Key)];
    }

    private static string Repr(ObjectLockRetention r) =>
        $"{{'Mode': {Py.Repr(r.Mode?.Value)}, 'RetainUntilDate': {Py.Repr(r.RetainUntilDate?.ToUniversalTime().ToString("O"))}}}";

    /// <summary>
    /// On an Object Lock bucket, GetObjectRetention of a key never written is NoSuchKey and makes
    /// no version, while a written key without retention is NoSuchObjectLockConfiguration until set.
    /// </summary>
    [Test]
    [DisplayName("s3.get-object-retention-of-a-never-written-key-rejected-no-such-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-ret-");
        await S3Fidelity.CreateNamedBucket(ctx, bucket, r => r.ObjectLockEnabledForBucket = true);
        ctx.OnCleanup(Teardown(() => s3.DeleteBucketAsync(bucket), "NoSuchBucket"));
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string written = "records/written.txt";
        var version = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = written, ContentBody = "retained bytes" })).VersionId;
        Ensure(
            version is not (null or "" or "null"),
            "a put to an Object Lock bucket must get a real version id, as Object Lock turns "
            + $"versioning on, but got {Py.Repr(version)}");
        ctx.OnCleanup(Teardown(
            () => s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = written, VersionId = version, BypassGovernanceRetention = true }),
            "NoSuchKey",
            "NoSuchVersion"));

        var unset = await Refusal(() => s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = written }));
        Ensure(
            unset == ("NoSuchObjectLockConfiguration", "The specified object does not have a ObjectLock configuration"),
            $"a written key with no retention must be NoSuchObjectLockConfiguration, got {S3Fidelity.Repr(unset)}");

        var now = FidelityTime.UtcNow.AddDays(1).UtcDateTime;
        var until = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, DateTimeKind.Utc);
        await s3.PutObjectRetentionAsync(new PutObjectRetentionRequest
        {
            BucketName = bucket,
            Key = written,
            Retention = new ObjectLockRetention { Mode = ObjectLockRetentionMode.Governance, RetainUntilDate = until },
        });
        var got = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = written })).Retention;
        Ensure(
            got.Mode?.Value == "GOVERNANCE" && got.RetainUntilDate?.ToUniversalTime() == until,
            $"the retention just set must read back as GOVERNANCE until {until:yyyy-MM-ddTHH:mm:ss}+00:00, got {Repr(got)}");

        const string absent = "records/never-written.txt";
        var refused = await Refusal(() => s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = absent }));
        Ensure(
            refused == ("NoSuchKey", "The specified key does not exist."),
            $"GetObjectRetention of a key never written must be NoSuchKey, got {S3Fidelity.Repr(refused)}");
        Ensure(
            (await Versions(s3, bucket, absent)).Count == 0,
            "the refused read must not create a version or delete marker for the absent key");
        var head = await S3Fidelity.HeadError(s3, bucket, absent, "expected a refusal, but the call succeeded");
        Ensure(head.Code == "404", $"HeadObject of the absent key must be 404, got {S3Fidelity.Repr(head)}");
        var kept = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = written })).Retention;
        Ensure(
            kept.Mode?.Value == got.Mode?.Value && kept.RetainUntilDate == got.RetainUntilDate,
            $"the written key's retention changed after the refusal: {Repr(kept)}");
    }
}
