// Translated from behavioral/s3/check_s3_csvcols_hardened_bucket_versioning_encryption_and_bpa_round_trip.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-hardened-bucket-versioning-encryption-and-bpa-round-trip</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsHardenedBucketVersioningEncryptionAndBpaRoundTrip
{
    /// <summary>
    /// The three hardening sub-resources the CSV bucket declares read back as declared, omissions
    /// included, and encryption and the public-access block stay exactly as declared once versioning
    /// moves to Suspended -- the one state PutBucketVersioning may legally move to from Enabled.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-hardened-bucket-versioning-encryption-and-bpa-round-trip")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await Carve(ctx, seed: false, tags: []);

        var ver = (await s3.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = bucket })).VersioningConfig?.Status?.Value;
        Ensure(ver == "Enabled", $"versioning must read Enabled; got {Py.Repr(ver)}");
        // The .NET SDK reports an absent MFADelete as false; botocore leaves the key out, so the document is read.
        var verXml = await S3CoreFidelity.RawBucketSubresource(ctx, bucket, "versioning");
        Ensure(
            !verXml.Contains("MfaDelete", StringComparison.Ordinal),
            $"MFADelete was never configured, so the key must be absent; got {Py.Repr(verXml)}");

        var before = await ReadEncryptionAndBpa(s3, bucket);
        var rules = before.Rules;
        Ensure(rules.Count == 1, $"exactly one default-encryption rule was declared; got {Py.Repr(rules)}");
        var (algorithm, keyId, bucketKeyEnabled) = rules[0];
        Ensure(algorithm == "AES256", $"SSE-S3 must read AES256; got {Py.Repr(rules[0])}");
        Ensure(keyId is null, $"an SSE-S3 rule carries no KMS key id, so the key must be absent; got {Py.Repr(rules[0])}");
        Ensure(
            bucketKeyEnabled == false,
            $"BucketKeyEnabled was not set, so it must default to False; got {Py.Repr(bucketKeyEnabled)}");

        Ensure(before.Bpa == (true, true, true, true), $"BLOCK_ALL must read all four flags True; got {Py.Repr(before.Bpa)}");

        await S3Fidelity.PutVersioning(s3, bucket, "Suspended");
        var suspended = (await s3.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = bucket })).VersioningConfig?.Status?.Value;
        Ensure(suspended == "Suspended", $"Suspended is the one legal next state from Enabled; got {Py.Repr(suspended)}");
        verXml = await S3CoreFidelity.RawBucketSubresource(ctx, bucket, "versioning");
        Ensure(
            !verXml.Contains("MfaDelete", StringComparison.Ordinal),
            "MFADelete was never configured, so the key must stay absent after the transition; "
            + $"got {Py.Repr(verXml)}");

        var after = await ReadEncryptionAndBpa(s3, bucket);
        Ensure(
            Py.Equal(after, before),
            "suspending versioning must not perturb the encryption or public-access-block "
            + "sub-resources, each written through its own separate API call; before "
            + $"{Py.Repr(before)}, after {Py.Repr(after)}");
    }

    /// <summary>
    /// <c>_read_encryption_and_bpa(s3, bucket)</c>: the two sub-resources a versioning change must not
    /// perturb, each rule as (SSEAlgorithm, KMSMasterKeyID, BucketKeyEnabled).
    /// </summary>
    private static async Task<(List<(string?, string?, bool?)> Rules, (bool?, bool?, bool?, bool?) Bpa)> ReadEncryptionAndBpa(IAmazonS3 s3, string bucket)
    {
        var rules = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration.ServerSideEncryptionRules
            .Select(r => (r.ServerSideEncryptionByDefault?.ServerSideEncryptionAlgorithm?.Value, r.ServerSideEncryptionByDefault?.ServerSideEncryptionKeyManagementServiceKeyId, r.BucketKeyEnabled))
            .ToList();
        var bpa = (await s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = bucket })).PublicAccessBlockConfiguration;
        return (rules, (bpa?.BlockPublicAcls, bpa?.IgnorePublicAcls, bpa?.BlockPublicPolicy, bpa?.RestrictPublicBuckets));
    }
}
