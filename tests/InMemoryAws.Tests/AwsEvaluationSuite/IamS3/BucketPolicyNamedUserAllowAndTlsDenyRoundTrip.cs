// Translated from behavioral/iam__s3/check_bucket_policy_named_user_allow_and_tls_deny_round_trip.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ProfileEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3;

/// <summary>iam__s3.bucket-policy-named-user-allow-and-tls-deny-round-trip</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyNamedUserAllowAndTlsDenyRoundTrip
{
    private const string Check = "iam__s3.bucket-policy-named-user-allow-and-tls-deny-round-trip";

    /// <summary>
    /// GetBucketPolicy round-trips a TLS-deny plus named-user-allow policy losslessly (Sids, order, user
    /// ARN principal, actions, resources, nested Bool condition), and GetBucketPolicyStatus reports it not
    /// public: a Principal "*" that only denies is not a public grant. Reference:
    /// https://docs.aws.amazon.com/AmazonS3/latest/API/API_GetBucketPolicyStatus.html
    /// </summary>
    [Test]
    [DisplayName("iam__s3.bucket-policy-named-user-allow-and-tls-deny-round-trip")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var iam = ctx.Iam;
        var est = await S3ProfileEstate.Build(ctx, Check);
        var bucket = est.Bucket;

        var got = JsonNode.Parse((await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy);
        Ensure(Py.Equal(got?["Version"], "2012-10-17"), $"policy Version came back as {Py.Repr(got?["Version"])}");
        var stmts = got?["Statement"];
        Ensure(stmts is JsonArray && stmts!.AsArray().Count == 2, $"the policy holds two statements; GetBucketPolicy returned {Py.Repr(stmts)}");
        Ensure(
            Py.Equal(stmts!.AsArray().Select(s => s?["Sid"]).ToList(), new List<JsonNode?> { "DenyInsecureTransport", "AllowDevProfileRead" }),
            $"statement order/Sids changed: {Py.Repr(stmts!.AsArray().Select(s => s?["Sid"]).ToList())}");
        var (deny, allow) = (stmts[0], stmts[1]);
        Ensure(
            Py.Equal(deny?["Condition"], new JsonObject { ["Bool"] = new JsonObject { ["aws:SecureTransport"] = "false" } }),
            $"the enforceSSL condition must survive as a nested Bool block; got {Py.Repr(deny?["Condition"])}");
        Ensure(
            Py.Equal((deny?["Effect"], deny?["Principal"], deny?["Action"]), ("Deny", new JsonObject { ["AWS"] = "*" }, "s3:*")),
            $"the Deny statement's effect/principal/action came back as {Py.Repr((deny?["Effect"], deny?["Principal"], deny?["Action"]))}");
        Ensure(
            Py.Equal(allow?["Principal"], new JsonObject { ["AWS"] = est.DevArn }),
            $"the grant must name the DEV user's ARN {Py.Repr(est.DevArn)}; got {Py.Repr(allow?["Principal"])}");
        Ensure(Py.Equal(allow?["Action"], new JsonArray("s3:GetObject", "s3:ListBucket")), $"granted actions came back as {Py.Repr(allow?["Action"])}");
        Ensure(
            Py.Equal(allow?["Resource"], new JsonArray($"arn:aws:s3:::{bucket}", $"arn:aws:s3:::{bucket}/*")),
            $"granted resources came back as {Py.Repr(allow?["Resource"])}");
        Ensure(
            !Dumps(got).Contains(est.StgArn, StringComparison.Ordinal),
            $"the STAGING user is not referenced by the policy, yet its ARN appears in {Py.Repr(got)}");

        var status = (await s3.GetBucketPolicyStatusAsync(new GetBucketPolicyStatusRequest { BucketName = bucket })).PolicyStatus;
        Ensure(
            Py.Equal(status, new PolicyStatus { IsPublic = false }),
            $"a deny-only wildcard plus a named-user grant is not public; PolicyStatus is {Py.Repr(status)}");
    }
}
