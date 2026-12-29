// Translated from behavioral/s3/check_versioning_configuration_without_status_rejected_on_enabled_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.versioning-configuration-without-status-rejected-on-enabled-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class VersioningConfigurationWithoutStatusRejectedOnEnabledBucket
{
    private const string Check = "versioning-configuration-without-status-rejected-on-enabled-bucket";
    private const string Code = "IllegalVersioningConfigurationException";
    private const string Message = "The Versioning element must be specified";

    /// <summary>
    /// On a versioning-enabled bucket, a body naming only MFADelete is refused
    /// IllegalVersioningConfigurationException and writes keep minting versions; Suspended is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.versioning-configuration-without-status-rejected-on-enabled-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-venabled-");
        const string key = "reports/daily.csv";
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);

        var (v1, nullBefore) = await S3StatuslessVersioning.PutUntilMinted(ctx, s3, bucket, key, "day,1\n");

        var got = await S3StatuslessVersioning.Refusal(ctx, bucket, "Disabled", "S3 accepted the versioning body");
        Ensure(got == (Code, 400, Message), $"an MFADelete-only body was refused with {S3Fidelity.Repr(got)}");

        var state = await S3StatuslessVersioning.State(ctx, bucket);
        Ensure(
            state == ("Enabled", null),
            $"after the refusal GetBucketVersioning reported {Py.Repr(state.Status)}/{Py.Repr(state.MfaDelete)}");
        var (v2, nullBetween) = await S3StatuslessVersioning.PutUntilMinted(ctx, s3, bucket, key, "day,2\n");
        Ensure(v2 != v1, $"a write after the refusal returned the first write's VersionId {Py.Repr(v2)}");
        List<string> expected = nullBefore || nullBetween ? [v1, v2, "null"] : [v1, v2];
        var seen = await AwaitVersions(ctx, s3, bucket, key, expected.Count);
        Ensure(Sorted(seen).SequenceEqual(Sorted(expected)), $"versions listed {Py.Repr(seen)}, expected {Py.Repr(expected)}");
        var old = await ReadVersion(s3, bucket, key, v1);
        Ensure(old.AsSpan().SequenceEqual("day,1\n"u8), $"the first version reads back {Py.Repr(old)}");

        await S3Fidelity.PutVersioning(s3, bucket, "Suspended");
        var paused = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(paused == "Suspended", $"Status Suspended read back {Py.Repr(paused)}");
        var v3 = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "day,3\n" });
        Ensure(v3.VersionId is null, $"a write on the suspended bucket returned VersionId {Py.Repr(v3.VersionId)}, expected none");
        seen = await AwaitVersions(ctx, s3, bucket, key, 3);
        Ensure(
            Sorted(seen).SequenceEqual(Sorted([v1, v2, "null"])),
            $"after suspending, versions are {Py.Repr(seen)}; the two minted ids must remain beside null");
    }

    private static IEnumerable<string> Sorted(List<string> ids) => ids.Order(StringComparer.Ordinal);

    /// <summary>Poll ListObjectVersions until the key shows <paramref name="count"/> versions; raise on timeout.</summary>
    private static Task<List<string>> AwaitVersions(FidelityContext ctx, AmazonS3Client s3, string bucket, string key, int count) =>
        S3StatuslessVersioning.VersionsUntil(
            ctx, s3, bucket, key, ids => ids.Count == count, seen => $"{Py.Repr(key)} never showed {count} versions; last listing {seen}");

    /// <summary>GetObject of one version, retried on NoSuchKey while newly enabled versioning propagates.</summary>
    private static async Task<byte[]> ReadVersion(AmazonS3Client s3, string bucket, string key, string versionId)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var response = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = versionId });
                return await S3Fidelity.ReadBody(response);
            }
            catch (AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchKey" && attempt < 7)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2.0, attempt) * 0.5, 8.0)));
        }
    }
}
