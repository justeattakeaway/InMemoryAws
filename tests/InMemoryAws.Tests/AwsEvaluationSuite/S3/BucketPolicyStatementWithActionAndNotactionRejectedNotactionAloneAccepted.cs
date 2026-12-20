// Translated from behavioral/s3/check_bucket_policy_statement_with_action_and_notaction_rejected_notaction_alone_accepted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Net;
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-policy-statement-with-action-and-notaction-rejected-notaction-alone-accepted</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyStatementWithActionAndNotactionRejectedNotactionAloneAccepted
{
    private const string Check = "bucket-policy-statement-with-action-and-notaction-rejected-notaction-alone-accepted";

    private static Task<PutBucketPolicyResponse> Put(IAmazonS3 s3, string bucket, JsonObject statement) =>
        s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(statement.DeepClone()) }.ToJsonString(),
        });

    /// <summary>The single statement GetBucketPolicy returns.</summary>
    private static async Task<JsonObject> Stored(IAmazonS3 s3, string bucket)
    {
        var doc = JsonNode.Parse((await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy)!;
        var stmts = doc["Statement"];
        Ensure(stmts is JsonArray { Count: 1 }, $"stored policy holds statements {stmts?.ToJsonString()}");
        return stmts![0]!.AsObject();
    }

    private static string Text(JsonNode? node) => node is null ? "None" : node.ToJsonString();

    /// <summary>
    /// A bucket policy statement using NotAction alone is accepted and read back with its NotAction,
    /// for Deny to '*' and Allow to the own account; one naming both Action and NotAction is refused.
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-policy-statement-with-action-and-notaction-rejected-notaction-alone-accepted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var account = ctx.Account;
        Ensure(account.All(char.IsAsciiDigit) && account.Length == 12, $"caller account has shape {account.Length} chars");
        var root = $"arn:aws:iam::{account}:root";

        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-notaction-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var objects = $"arn:aws:s3:::{bucket}/*";

        var deny = new JsonObject
        {
            ["Sid"] = "DenyAllButReadWrite",
            ["Effect"] = "Deny",
            ["Principal"] = "*",
            ["NotAction"] = new JsonArray("s3:GetObject", "s3:PutObject"),
            ["Resource"] = objects,
        };
        var resp = await Put(s3, bucket, deny);
        Ensure(resp.HttpStatusCode == HttpStatusCode.NoContent, $"PutBucketPolicy of the Deny NotAction statement answered {(int)resp.HttpStatusCode}, expected 204");
        var got = await Stored(s3, bucket);
        Ensure(JsonNode.DeepEquals(got["NotAction"], new JsonArray("s3:GetObject", "s3:PutObject")), $"stored Deny statement carries NotAction {Text(got["NotAction"])}");
        Ensure(!got.ContainsKey("Action") && got["Effect"]?.GetValue<string>() == "Deny", $"stored Deny statement is {got.ToJsonString()}");

        var allow = new JsonObject
        {
            ["Sid"] = "AllowOwnAccountAllButDelete",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = root },
            ["NotAction"] = "s3:DeleteObject",
            ["Resource"] = objects,
        };
        resp = await Put(s3, bucket, allow);
        Ensure(resp.HttpStatusCode == HttpStatusCode.NoContent, $"PutBucketPolicy of the Allow NotAction statement answered {(int)resp.HttpStatusCode}, expected 204");
        got = await Stored(s3, bucket);
        Ensure(JsonNode.DeepEquals(got["NotAction"], JsonValue.Create("s3:DeleteObject")), $"stored Allow statement carries NotAction {Text(got["NotAction"])}");
        Ensure(
            JsonNode.DeepEquals(got["Principal"], new JsonObject { ["AWS"] = root }),
            $"stored Allow statement names a principal of shape {got["Principal"]?.GetValueKind()}, not the caller's account root");

        var both = allow.DeepClone().AsObject();
        both["Sid"] = "ActionBesideNotAction";
        both["Action"] = "s3:GetObject";
        var (code, message) = await S3Fidelity.ErrorPair(() => Put(s3, bucket, both), "expected the call to be refused, but it succeeded");
        Ensure(
            (code, message) == ("MalformedPolicy", "Statement/policy already has instance of Action"),
            $"a statement with both Action and NotAction was refused {S3Fidelity.Repr((code, message))}");
        got = await Stored(s3, bucket);
        Ensure(
            got["Sid"]?.GetValue<string>() == "AllowOwnAccountAllButDelete" && !got.ContainsKey("Action"),
            $"the refused policy replaced the stored one: {got.ToJsonString()}");

        var neighbour = both.DeepClone().AsObject();
        neighbour.Remove("Action");
        resp = await Put(s3, bucket, neighbour);
        Ensure(resp.HttpStatusCode == HttpStatusCode.NoContent, $"the same statement without Action answered {(int)resp.HttpStatusCode}");
        got = await Stored(s3, bucket);
        Ensure(
            got["Sid"]?.GetValue<string>() == "ActionBesideNotAction" && JsonNode.DeepEquals(got["NotAction"], JsonValue.Create("s3:DeleteObject")),
            $"after the accepted neighbour the stored statement is {got.ToJsonString()}");
    }
}
