// Translated from behavioral/s3/check_noncurrent_expiration_on_unversioned_bucket_reads_back_unchanged_after_versioning_changes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.noncurrent-expiration-on-unversioned-bucket-reads-back-unchanged-after-versioning-changes</summary>
[Category("AwsEvaluationSuite")]
public sealed class NoncurrentExpirationOnUnversionedBucketReadsBackUnchangedAfterVersioningChanges
{
    private const string Key = "ledgers/branch-07.csv";

    private static LifecycleRule Rule() => new()
    {
        Id = "trim-old-ledgers",
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { Prefix = "ledgers/" },
        NoncurrentVersionExpiration = new LifecycleRuleNoncurrentVersionExpiration { NoncurrentDays = 9, NewerNoncurrentVersions = 2 },
    };

    /// <summary>The rule as boto3 parses it back: <c>_RULE</c>.</summary>
    private static readonly Dictionary<string, object?> Expected = new(StringComparer.Ordinal)
    {
        ["ID"] = "trim-old-ledgers",
        ["Status"] = "Enabled",
        ["Filter"] = new Dictionary<string, object?> { ["Prefix"] = "ledgers/" },
        ["NoncurrentVersionExpiration"] = new Dictionary<string, object?> { ["NoncurrentDays"] = 9, ["NewerNoncurrentVersions"] = 2 },
    };

    /// <summary>
    /// A noncurrent-version expiration rule is accepted on a bucket that has never been versioned,
    /// and reads back identically once versioning is enabled and again once it is suspended.
    /// </summary>
    [Test]
    [DisplayName("s3.noncurrent-expiration-on-unversioned-bucket-reads-back-unchanged-after-versioning-changes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ncvx-");
        await S3Fidelity.TagBucket(s3, bucket, "noncurrent-expiration-on-unversioned-bucket-reads-back-unchanged-after-versioning-changes");

        var status = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(status is null, $"a new bucket reported versioning status {Py.Repr(status)}");

        await S3Fidelity.PutLifecycle(s3, bucket, Rule());
        var stored = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        Ensure(Py.Equal(stored, new List<Dictionary<string, object?>> { Expected }), $"on the unversioned bucket the rules read back as {Py.Repr(stored)}");

        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");
        var first = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "opening balance" })).VersionId;
        var second = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "closing balance" })).VersionId;
        Ensure(
            first != second && first != "null" && second != "null",
            $"two writes after enabling versioning returned version ids of shape {Py.Repr((first?.Length, second?.Length))}");
        var versions = (await S3Fidelity.AllVersions(s3, bucket)).Versions
            .Where(v => v.Key.StartsWith(Key, StringComparison.Ordinal))
            .Select(v => (v.VersionId == second, v.IsLatest == true))
            .ToList();
        Ensure(
            versions.Order().SequenceEqual([(false, false), (true, true)]),
            $"the key's versions (is-second, is-latest) were {Py.Repr(versions)}");
        using (var old = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = first }))
        {
            var bytes = await S3Fidelity.ReadBody(old);
            Ensure(bytes.SequenceEqual("opening balance"u8.ToArray()), $"the noncurrent version read back {Py.Repr(bytes)}");
        }

        var enabled = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        Ensure(Py.Equal(enabled, new List<Dictionary<string, object?>> { Expected }), $"with versioning enabled the rules read back as {Py.Repr(enabled)}");

        await S3Fidelity.PutVersioning(s3, bucket, "Suspended");
        var suspended = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        Ensure(Py.Equal(suspended, new List<Dictionary<string, object?>> { Expected }), $"with versioning suspended the rules read back as {Py.Repr(suspended)}");
    }
}
