// Translated from behavioral/s3/check_put_bucket_versioning_lowercase_status_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-versioning-lowercase-status-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketVersioningLowercaseStatusRejected
{
    private const string SchemaRefusal =
        "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>
    /// Versioning Status is case-sensitive: 'enabled' is refused with MalformedXML and overwrites
    /// keep replacing the single null version, while 'Enabled' makes the next overwrite a new version.
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-versioning-lowercase-status-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-verstat-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        const string key = "ledger.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "first" });

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutVersioning(s3, bucket, "enabled", ctx),
            "PutBucketVersioning with Status 'enabled' was accepted");
        Ensure(got == ("MalformedXML", SchemaRefusal), $"expected MalformedXML with the schema message, got {S3Fidelity.Repr(got)}");

        var state = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(state is null, $"refused call still set versioning: {Py.Repr(state)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "second" });
        var unversioned = await VersionIds(s3, bucket, key);
        Ensure(
            unversioned.SequenceEqual(["null"]),
            $"an overwrite in a never-versioned bucket should leave one null version, got {Py.Repr(unversioned)}");

        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");
        var status = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(status == "Enabled", $"after Status 'Enabled' the bucket reports {Py.Repr(status)}");

        var third = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "third" });
        var newId = third.VersionId;
        Ensure(!string.IsNullOrEmpty(newId) && newId != "null", $"a versioned write returned VersionId {Py.Repr(newId)}");

        var versions = await VersionIds(s3, bucket, key);
        List<string> expected = ["null", newId!];
        Ensure(
            versions.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal)),
            $"expected the null version plus one real version, got {versions.Count} ids {Py.Repr(versions)}");
        byte[] kept;
        using (var nullVersion = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = "null" }))
        {
            kept = await S3Fidelity.ReadBody(nullVersion);
        }

        Ensure(kept.AsSpan().SequenceEqual("second"u8), $"the null version should hold the pre-versioning bytes, got {Py.Repr(kept)}");
        var latest = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(latest.AsSpan().SequenceEqual("third"u8), $"the current version should be the last write, got {Py.Repr(latest)}");
    }

    /// <summary><c>_version_ids(s3, bucket, key)</c>: every VersionId S3 lists for exactly <paramref name="key"/>.</summary>
    private static async Task<List<string>> VersionIds(IAmazonS3 s3, string bucket, string key)
    {
        var listing = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = key });
        return [.. (listing.Versions ?? []).Where(v => v.IsDeleteMarker != true && v.Key == key).Select(v => v.VersionId)];
    }
}
