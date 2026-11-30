// Translated from behavioral/s3/check_s3_enforce_tls_deny_policy_round_trips_as_json.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-enforce-tls-deny-policy-round-trips-as-json</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3EnforceTlsDenyPolicyRoundTripsAsJson
{
    /// <summary>
    /// An enforce-TLS Deny bucket policy (aws:SecureTransport "false", two Resources) reads back as the same
    /// JSON document, and GetBucketPolicyStatus reports IsPublic=False for it.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-enforce-tls-deny-policy-round-trips-as-json")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.HardenedBucket(ctx, "sim2real-scn-tls-");

        // _partition(ctx): the partition from the caller's own ARN, rather than a hard-coded `aws`.
        var partition = ctx.CallerArn.Split(':')[1];
        var policy = S3Fidelity.EnforceSslPolicy(bucket, "EnforceTls", partition);
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy.ToJsonString() });
        var got = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(got, policy), $"the policy must round-trip as the same document; got {S3Fidelity.ReprJson(got)}");
        var isPublic = await S3Fidelity.PolicyIsPublic(s3, bucket);
        Ensure(isPublic == false, $"a Deny-only policy grants nothing, so IsPublic must be False; got {{'IsPublic': {Py.Repr(isPublic)}}}");

        // The deny applies to non-TLS requests only: a TLS listing still succeeds, and still sees nothing.
        Ensure((await S3CoreFidelity.ListAllKeys(s3, bucket)).Count == 0, "the fresh bucket must list no objects over TLS");
    }
}
