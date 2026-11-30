// Translated from behavioral/s3/check_s3_csv_estate_bucket_config_round_trips.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-estate-bucket-config-round-trips</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvEstateBucketConfigRoundTrips
{
    /// <summary>
    /// Versioning reads back Enabled, the keyless aws:kms default reads back with BucketKeyEnabled
    /// false, all four public-access-block flags read back true though none was ever requested, and
    /// the deny-insecure-transport policy round-trips statement for statement.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-estate-bucket-config-round-trips")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-cfg-");
        var arn = $"arn:aws:s3:::{bucket}";
        var resources = new[] { arn, $"{arn}/*" };
        var condition = JsonNode.Parse("""{"Bool": {"aws:SecureTransport": "false"}}""")!;
        var stmt = new JsonObject
        {
            ["Effect"] = "Deny",
            ["Principal"] = new JsonObject { ["AWS"] = "*" },
            ["Action"] = "s3:*",
            ["Resource"] = new JsonArray([.. resources.Select(r => JsonValue.Create(r))]),
            ["Condition"] = condition.DeepClone(),
        };
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(stmt) }.ToJsonString(),
        });
        var ver = (await s3.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = bucket })).VersioningConfig?.Status?.Value;
        Ensure(ver == "Enabled", $"versioning must read Enabled; got {Py.Repr(ver)}");
        var rules = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration.ServerSideEncryptionRules;
        var byDefault = rules[0].ServerSideEncryptionByDefault;
        var shape = (rules.Count, byDefault?.ServerSideEncryptionAlgorithm?.Value, byDefault?.ServerSideEncryptionKeyManagementServiceKeyId is not null);
        Ensure(shape == (1, "aws:kms", false), $"one aws:kms rule naming no key must round-trip; got {Py.Repr(shape)}");
        Ensure(rules[0].BucketKeyEnabled == false, $"BucketKeyEnabled must default to false; got {Py.Repr(rules[0].BucketKeyEnabled)}");
        var pab = (await s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = bucket })).PublicAccessBlockConfiguration;
        var flags = (pab?.BlockPublicAcls, pab?.IgnorePublicAcls, pab?.BlockPublicPolicy, pab?.RestrictPublicBuckets);
        Ensure(flags == (true, true, true, true), $"a new bucket must block all public access; got {Py.Repr(flags)}");
        var policy = JsonNode.Parse((await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy)!;
        var got = policy["Statement"]!.AsArray();
        Ensure(got.Count == 1, $"the policy must hold the one statement written; got {got.ToJsonString()}");
        var only = got[0]!;
        var gotResources = only["Resource"]!.AsArray().Select(r => (string)r!).Order(StringComparer.Ordinal).ToList();
        Ensure(
            (string?)only["Effect"] == "Deny"
            && only["Action"] is JsonValue action && (string?)action == "s3:*"
            && gotResources.SequenceEqual(resources.Order(StringComparer.Ordinal))
            && JsonNode.DeepEquals(only["Condition"], condition),
            $"the deny-insecure-transport statement must round-trip; got {only.ToJsonString()}");
    }
}
