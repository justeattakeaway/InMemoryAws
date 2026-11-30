// Translated from behavioral/s3/check_s3_objver_versioned_hardened_bucket_config_round_trips.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-versioned-hardened-bucket-config-round-trips</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverVersionedHardenedBucketConfigRoundTrips
{
    /// <summary>
    /// Versioning, SSE-S3 and the public-access block read back as set: Status=Enabled without
    /// MFADelete, BucketKeyEnabled=false with SSE-C blocked by default, all four PAB flags true, and a
    /// new object is SSE-S3 encrypted and versioned.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-versioned-hardened-bucket-config-round-trips")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-cfg-");
        await s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
            {
                ServerSideEncryptionRules =
                [
                    new ServerSideEncryptionRule
                    {
                        ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = ServerSideEncryptionMethod.AES256 },
                    },
                ],
            },
        });
        await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest
        {
            BucketName = bucket,
            PublicAccessBlockConfiguration = new PublicAccessBlockConfiguration
            {
                BlockPublicAcls = true,
                IgnorePublicAcls = true,
                BlockPublicPolicy = true,
                RestrictPublicBuckets = true,
            },
        });
        var ver = (await s3.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = bucket })).VersioningConfig?.Status?.Value;
        // The .NET SDK reports an absent MFADelete as false; botocore leaves the key out, so the document is read.
        var verXml = await S3CoreFidelity.RawBucketSubresource(ctx, bucket, "versioning");
        Ensure(
            ver == "Enabled" && !verXml.Contains("MfaDelete", StringComparison.Ordinal),
            "versioning must read back exactly Status=Enabled, with MFADelete OMITTED because it was never "
            + $"set; got {Py.Repr(verXml)}");
        var rules = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration.ServerSideEncryptionRules;
        Ensure(rules.Count == 1, $"one encryption rule; got {Py.Repr(rules.Count)}");
        var byDefault = (rules[0].ServerSideEncryptionByDefault?.ServerSideEncryptionAlgorithm?.Value, rules[0].ServerSideEncryptionByDefault?.ServerSideEncryptionKeyManagementServiceKeyId);
        Ensure(byDefault == ("AES256", null), $"the default must be SSE-S3 with no KMS key id; got {Py.Repr(byDefault)}");
        Ensure(
            rules[0].BucketKeyEnabled == false,
            $"BucketKeyEnabled was not set and must read back false, not absent; got {Py.Repr(rules[0].BucketKeyEnabled)}");
        var blocked = rules[0].BlockedEncryptionTypes?.EncryptionType?.ToList();
        Ensure(
            blocked is ["SSE-C"],
            $"a new bucket's encryption rule reports SSE-C as blocked by default; got {Py.Repr(blocked)}");
        var pab = (await s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = bucket })).PublicAccessBlockConfiguration;
        var flags = (pab?.BlockPublicAcls, pab?.IgnorePublicAcls, pab?.BlockPublicPolicy, pab?.RestrictPublicBuckets);
        Ensure(flags == (true, true, true, true), $"all four public-access flags must read back true; got {Py.Repr(flags)}");
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = ProdKey, InputStream = new MemoryStream(ProdBody) });
        Ensure(
            put.ServerSideEncryptionMethod?.Value == "AES256" && !string.IsNullOrEmpty(put.VersionId),
            "a write into the configured bucket is SSE-S3 encrypted and versioned; got "
            + Py.Repr(new Dictionary<string, string?> { ["ServerSideEncryption"] = put.ServerSideEncryptionMethod?.Value, ["VersionId"] = put.VersionId }));
    }
}
