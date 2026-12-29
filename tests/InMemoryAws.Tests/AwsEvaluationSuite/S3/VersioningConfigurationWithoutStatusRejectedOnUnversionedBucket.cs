// Translated from behavioral/s3/check_versioning_configuration_without_status_rejected_on_unversioned_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.versioning-configuration-without-status-rejected-on-unversioned-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class VersioningConfigurationWithoutStatusRejectedOnUnversionedBucket
{
    private const string Check = "versioning-configuration-without-status-rejected-on-unversioned-bucket";
    private static readonly (string? Code, int Status, string? Message) NoStatus =
        ("IllegalVersioningConfigurationException", 400, "The Versioning element must be specified");

    /// <summary>
    /// A VersioningConfiguration with no Status is refused IllegalVersioningConfigurationException
    /// and leaves a never-versioned bucket unversioned; the same bucket accepts Status Enabled.
    /// </summary>
    [Test]
    [DisplayName("s3.versioning-configuration-without-status-rejected-on-unversioned-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-vnostatus-");
        const string key = "ledger/entry.txt";
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var first = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "first" });
        Ensure(first.VersionId is null, $"an unversioned bucket's PutObject returned {Py.Repr(first.VersionId)}");

        foreach (var mfaDelete in new[] { null, "Disabled" })
        {
            var got = await S3StatuslessVersioning.Refusal(ctx, bucket, mfaDelete, "the versioning request was accepted");
            Ensure(
                got == NoStatus,
                $"VersioningConfiguration {(mfaDelete is null ? "{}" : "{'MFADelete': 'Disabled'}")} without Status was refused with {S3Fidelity.Repr(got)}");
        }

        var state = await S3StatuslessVersioning.State(ctx, bucket);
        Ensure(
            state == (null, null),
            $"after the refusals GetBucketVersioning reported {Py.Repr(state.Status)}/{Py.Repr(state.MfaDelete)}");
        var second = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "second" });
        Ensure(second.VersionId is null, $"PutObject after the refusals returned {Py.Repr(second.VersionId)}");
        var ids = await VersionsUntil(v => v is ["null"]);
        Ensure(ids is ["null"], $"the overwrite left versions {Py.Repr(ids)}, expected the one null version");
        var content = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(content.AsSpan().SequenceEqual("second"u8), $"the unversioned overwrite reads back {Py.Repr(content)}");

        await S3Fidelity.EnableVersioning(s3, bucket);
        var enabled = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(enabled == "Enabled", $"Status Enabled read back {Py.Repr(enabled)}");
        var (minted, _) = await S3StatuslessVersioning.PutUntilMinted(ctx, s3, bucket, key, "third");
        ids = await VersionsUntil(v => v.Count == 2);
        Ensure(
            ids.Order(StringComparer.Ordinal).SequenceEqual(new[] { "null", minted }.Order(StringComparer.Ordinal)),
            $"after enabling, versions are {Py.Repr(ids)}; expected the null version and the minted one");

        Task<List<string>> VersionsUntil(Func<List<string>, bool> settled) =>
            S3StatuslessVersioning.VersionsUntil(
                ctx, s3, bucket, key, settled, seen => $"ListObjectVersions for {Py.Repr(key)} never settled; last saw {seen}");
    }
}
