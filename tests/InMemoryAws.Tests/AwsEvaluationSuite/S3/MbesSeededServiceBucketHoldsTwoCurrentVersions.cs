// Translated from behavioral/s3/check_mbes_seeded_service_bucket_holds_two_current_versions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-seeded-service-bucket-holds-two-current-versions</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesSeededServiceBucketHoldsTwoCurrentVersions
{
    /// <summary>
    /// A seeded versioned bucket holds exactly the two derived keys, each with one current version.
    ///
    /// No DeleteMarkers key is returned, and the bucket default applies SSE-S3 to unencrypted puts.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-seeded-service-bucket-holds-two-current-versions")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "auth");
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = S3Fidelity.DenyInsecureTransportPolicy(bucket) });

        var service = Service(bucket);
        var seed = new Dictionary<string, byte[]> { [$"{service}-file1.txt"] = File1, [$"{service}-file2.txt"] = File2 };
        foreach (var (key, body) in seed)
        {
            // No ServerSideEncryption on the request: the bucket default must apply it.
            await Put(s3, bucket, key, body);
        }

        Ensure(
            (await s3.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = bucket })).VersioningConfig.Status == VersionStatus.Enabled,
            "the seeded bucket must report versioning Enabled");
        var resp = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket });
        var versions = (resp.Versions ?? []).Where(v => v.IsDeleteMarker != true).ToList();
        var markers = (resp.Versions ?? []).Where(v => v.IsDeleteMarker == true).ToList();
        var listedKeys = versions.Select(v => v.Key).ToList();
        Ensure(versions.Count == 2, $"two seeded keys must list exactly two versions; listed {Py.Repr(listedKeys)}");
        var seedKeys = seed.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(
            listedKeys.Order(StringComparer.Ordinal).SequenceEqual(seedKeys),
            $"the listed keys must be the derived seed keys {Py.Repr(seedKeys)}; got {Py.Repr(listedKeys.Order(StringComparer.Ordinal).ToList())}");
        Ensure(
            versions.All(v => v.IsLatest == true),
            $"each key's only version must be its latest; got {Py.Repr(versions.Select(v => (v.Key, v.IsLatest)).ToList())}");
        Ensure(
            versions.All(v => !string.IsNullOrEmpty(v.VersionId) && v.VersionId != "null"),
            $"a versioned bucket must mint a real version id; got {Py.Repr(versions.Select(v => v.VersionId).ToList())}");
        Ensure(markers.Count == 0, $"a bucket that never saw a delete must OMIT DeleteMarkers, not list it empty; got {Py.Repr(markers.Select(v => v.Key).ToList())}");
        Ensure(resp.IsTruncated == false, $"two versions must fit one page; got {Py.Repr(resp.IsTruncated)}");

        foreach (var (key, body) in seed)
        {
            using var got = await s3.GetObjectAsync(bucket, key);
            Ensure((await S3Fidelity.ReadBody(got)).SequenceEqual(body), $"{key} must read back as seeded");
            Ensure(
                got.ServerSideEncryptionMethod == ServerSideEncryptionMethod.AES256,
                $"the bucket default must encrypt {key} with SSE-S3; it reports {Py.Repr(got.ServerSideEncryptionMethod?.Value)}");
        }
    }
}
