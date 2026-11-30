// Translated from behavioral/s3/check_s3_csvcols_enforce_ssl_policy_round_trips_and_is_not_public.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-enforce-ssl-policy-round-trips-and-is-not-public</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsEnforceSslPolicyRoundTripsAndIsNotPublic
{
    /// <summary>
    /// The enforceSSL bucket policy round-trips structurally (one Deny, s3:*, both resource ARNs as a list,
    /// the string-valued SecureTransport condition); GetBucketPolicyStatus says non-public.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-enforce-ssl-policy-round-trips-and-is-not-public")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.HardenedBucket(ctx, "sim2real-scn-csvcols-", b => S3Fidelity.EnforceSslPolicy(b));

        var doc = await S3Fidelity.StoredPolicy(s3, bucket);
        var stmts = doc?["Statement"] as JsonArray ?? [];
        Ensure(stmts.Count == 1, $"exactly one statement was put; GetBucketPolicy returned {S3Fidelity.ReprJson(stmts)}");
        var st = stmts[0]!;
        Ensure(st["Effect"]?.GetValue<string>() == "Deny", $"the statement must stay a Deny; got {S3Fidelity.ReprJson(st)}");
        Ensure(st["Action"] is JsonValue action && action.GetValue<string>() == "s3:*", $"the action must stay 's3:*'; got {S3Fidelity.ReprJson(st["Action"])}");
        var resources = (st["Resource"] as JsonArray ?? []).Select(r => r?.GetValue<string>()).Order(StringComparer.Ordinal).ToList();
        Ensure(
            resources.SequenceEqual(new[] { $"arn:aws:s3:::{bucket}", $"arn:aws:s3:::{bucket}/*" }.Order(StringComparer.Ordinal)),
            $"both the bucket ARN and its object ARN must survive as a list; got {S3Fidelity.ReprJson(st["Resource"])}");
        Ensure(
            JsonNode.DeepEquals(st["Condition"], new JsonObject { ["Bool"] = new JsonObject { ["aws:SecureTransport"] = "false" } }),
            $"the SecureTransport condition must round-trip with its string value; got {S3Fidelity.ReprJson(st["Condition"])}");
        var isPublic = await S3Fidelity.PolicyIsPublic(s3, bucket);
        Ensure(isPublic == false, $"a deny-only policy grants nothing, so the bucket must not be public; got {{'IsPublic': {Py.Repr(isPublic)}}}");
    }
}
