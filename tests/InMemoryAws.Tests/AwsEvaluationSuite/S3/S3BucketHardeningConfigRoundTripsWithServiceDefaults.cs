// Translated from behavioral/s3/check_s3_bucket_hardening_config_round_trips_with_service_defaults.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-bucket-hardening-config-round-trips-with-service-defaults</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3BucketHardeningConfigRoundTripsWithServiceDefaults
{
    private static readonly Dictionary<string, string> Tags = new()
    {
        ["Environment"] = "Testing",
        ["Purpose"] = "AIOperations",
        ["Owner"] = "AITeam",
        ["Project"] = "AITesting",
    };

    /// <summary>
    /// A bucket's public access block, AES256 default encryption, versioning and tags all read back as
    /// set, and the keys never sent stay absent: no KMS key id under the AES256 rule and no MFADelete on
    /// the versioning configuration.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-bucket-hardening-config-round-trips-with-service-defaults")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-hardened-");

        await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest
        {
            BucketName = bucket,
            PublicAccessBlockConfiguration = S3Fidelity.Block(acls: true, ignoreAcls: true, policy: true, restrict: true),
        });
        await S3SseInv.SetDefault(s3, bucket, "AES256");
        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [.. Tags.Select(t => new Tag { Key = t.Key, Value = t.Value })] });

        // --- 1. all four public-access booleans survive as booleans, not as truthy strings.
        var pab = await S3Fidelity.PabDocument(s3, bucket);
        var wantPab = new Dictionary<string, object?>
        {
            ["BlockPublicAcls"] = true,
            ["IgnorePublicAcls"] = true,
            ["BlockPublicPolicy"] = true,
            ["RestrictPublicBuckets"] = true,
        };
        Ensure(Py.Equal(pab, wantPab), $"the public-access block did not round-trip: {Py.Repr(pab)}");

        // --- 2. encryption: the nested structure is intact and the KMS key id stays ABSENT for AES256.
        var rules = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration?.ServerSideEncryptionRules ?? [];
        Ensure(rules.Count == 1, $"expected exactly 1 encryption rule, got {Py.Repr(rules.Select(S3SseInv.Rule).ToList())}");
        var byDefault = rules[0].ServerSideEncryptionByDefault;
        Ensure(byDefault is not null, $"ApplyServerSideEncryptionByDefault must stay a nested map, got {Py.Repr(S3SseInv.Rule(rules[0]))}");
        Ensure(byDefault.ServerSideEncryptionAlgorithm?.Value == "AES256", $"SSEAlgorithm is {Py.Repr(byDefault.ServerSideEncryptionAlgorithm?.Value)}, expected 'AES256'");
        Ensure(
            byDefault.ServerSideEncryptionKeyManagementServiceKeyId is null,
            $"an AES256 rule declares no KMS key, but the default came back carrying KMSMasterKeyID={Py.Repr(byDefault.ServerSideEncryptionKeyManagementServiceKeyId)} -- that changes which key data is encrypted under");

        // --- 3. versioning: Status survives, and MFADelete stays absent (it was never requested).
        // The .NET SDK reads an absent MfaDelete as false, so MFADelete is read off the wire.
        var ver = await S3CoreFidelity.RawBucketSubresource(ctx, bucket, "versioning");
        Ensure(ver.Contains("<Status>Enabled</Status>", StringComparison.Ordinal), $"versioning status is not Enabled: {ver}");
        Ensure(!ver.Contains("MfaDelete", StringComparison.Ordinal), $"MFADelete was never configured but GetBucketVersioning returned {ver}");

        // --- 4. tagging: exactly the four tags, no more.
        var tagSet = (await s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket })).TagSet.ToDictionary(t => t.Key, t => t.Value);
        Ensure(Py.Equal(tagSet, Tags), $"bucket tags are {Py.Repr(tagSet)}, expected exactly {Py.Repr(Tags)}");

        // --- 5. versioning is ENFORCED, not merely declared: two puts of the same key keep two
        //        versions. This is the one claim above that a config echo cannot fake.
        foreach (var body in new[] { "v1", "v2" })
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "deals.csv", ContentBody = body });
        }

        var versions = (await S3Fidelity.Versions(s3, bucket, "deals.csv")).Select(v => v.VersionId).ToList();
        Ensure(versions.Count == 2, $"versioning is Enabled so two puts must retain two versions, found {Py.Repr(versions)}");
        Ensure(
            !versions.Contains("null"),
            $"an unversioned put yields the 'null' version id; got {Py.Repr(versions)}, which means the Enabled status is cosmetic");
    }
}
