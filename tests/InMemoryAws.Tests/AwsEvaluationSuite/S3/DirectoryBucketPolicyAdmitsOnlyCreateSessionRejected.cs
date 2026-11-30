// Translated from behavioral/s3/check_directory_bucket_policy_admits_only_create_session_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-policy-admits-only-create-session-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketPolicyAdmitsOnlyCreateSessionRejected
{
    private const string NoPolicy = "The bucket policy does not exist";

    /// <summary>Availability Zone ids that serve S3 Express One Zone directory buckets, per region.</summary>
    private static readonly Dictionary<string, string> ExpressZone = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az1",
        ["eu-west-1"] = "euw1-az1",
        ["ap-northeast-1"] = "apne1-az1",
    };

    /// <summary>
    /// A directory bucket, addressed by its base--zone-id--x-s3 name, stores a policy granting
    /// s3express:CreateSession on its s3express ARN and refuses one naming any other action.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-policy-admits-only-create-session-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        if (!ExpressZone.TryGetValue(ctx.Region, out var zone))
        {
            throw Fail($"no S3 Express One Zone Availability Zone id is listed for {Py.Repr(ctx.Region)}");
        }

        var s3 = ctx.S3Control;
        var bucket = $"{FidelityContext.UniqueName("sim2real-dbp-")}--{zone}--x-s3";

        var made = await S3Fidelity.CreateDirectoryBucketRaw(s3, bucket, zone);
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(s3, bucket));
        var arn = made.BucketArn ?? string.Empty;
        var parts = arn.Split(':');
        Ensure(
            parts.Length == 6 && parts[2..5].SequenceEqual(["s3express", ctx.Region, ctx.Account]) && parts[5] == $"bucket/{bucket}",
            $"CreateBucket returned BucketArn of shape {Py.Repr(parts.Length >= 5 ? parts[2..5] : parts)} with resource "
            + $"{Py.Repr(parts.Length >= 6 ? parts[5..] : Array.Empty<string>())}, expected s3express/{ctx.Region}/<account> and bucket/<name>");

        var bad = Policy(ctx.Account, arn, "s3:GetObject");
        var got = await S3Fidelity.ErrorPair(
            () => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = bad }),
            "the call was expected to be refused but returned a success");
        Ensure(got == ("MalformedPolicy", "Policy has invalid action"), $"a directory bucket policy granting s3:GetObject was answered {S3Fidelity.Repr(got)}");
        var missing = S3Fidelity.Botocore(await S3Fidelity.RawError(ctx, "GET", $"{bucket}?policy", "the call was expected to be refused but returned a success"));
        Ensure(missing == ("NoSuchBucketPolicy", NoPolicy), $"the refused policy left something readable: {S3Fidelity.Repr(missing)}");

        var good = Policy(ctx.Account, arn, "s3express:CreateSession");
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = good });
        ctx.OnCleanup(() => FidelityContext.CaptureError(() => s3.DeleteBucketPolicyAsync(bucket)));
        var stored = JsonNode.Parse((await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy)!;
        var statements = stored["Statement"] as JsonArray ?? [];
        Ensure(statements.Count == 1, $"expected one stored statement, read {statements.Count}");
        var st = statements[0]!;
        var action = st["Action"] is JsonValue a && a.TryGetValue<string>(out var text) ? text : null;
        var resource = st["Resource"] is JsonValue r && r.TryGetValue<string>(out var res) ? res : null;
        Ensure(
            action == "s3express:CreateSession" && resource == arn,
            $"stored statement Action={Py.Repr(action ?? st["Action"]?.ToJsonString())}, Resource matches ARN: {(resource == arn ? "True" : "False")}");

        await s3.DeleteBucketPolicyAsync(bucket);
        var gone = S3Fidelity.Botocore(await S3Fidelity.RawError(ctx, "GET", $"{bucket}?policy", "the call was expected to be refused but returned a success"));
        Ensure(gone == ("NoSuchBucketPolicy", NoPolicy), $"after DeleteBucketPolicy the read was answered {S3Fidelity.Repr(gone)}");
    }

    private static string Policy(string account, string bucketArn, string action) => JsonSerializer.Serialize(new
    {
        Version = "2012-10-17",
        Statement = new[]
        {
            new { Sid = "OwnAccountSessions", Effect = "Allow", Principal = new { AWS = account }, Action = action, Resource = bucketArn },
        },
    });
}
