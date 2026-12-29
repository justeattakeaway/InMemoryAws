// Translated from behavioral/s3/check_bucket_policy_request_object_tag_keys_unlisted_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-policy-request-object-tag-keys-unlisted-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyRequestObjectTagKeysUnlistedKeyRejected
{
    private const string Check = "bucket-policy-request-object-tag-keys-unlisted-key-rejected";

    private static async Task<Dictionary<string, object?>> TagSet(IAmazonS3 s3, string bucket, string key) =>
        S3Fidelity.TagSetAsMap(await S3Fidelity.ReadObjectTagSet(s3, bucket, key));

    /// <summary>
    /// A Deny on s3:PutObject when any s3:RequestObjectTagKeys value is outside an allowed list
    /// refuses an upload tagged with another key, alone or beside an allowed one, and no object lands;
    /// an upload tagged only with the allowed key, or untagged, is stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/tagging-and-policies.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-policy-request-object-tag-keys-unlisted-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-tagkeys-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = S3PolicyConditionProbes.DenyPolicy(
                ctx,
                "OnlyTeamTagOnUpload",
                "s3:PutObject",
                $"{bucket}/*",
                new JsonObject { ["ForAnyValue:StringNotEquals"] = new JsonObject { ["s3:RequestObjectTagKeys"] = new JsonArray("team") } }),
        });
        ctx.OnCleanup(() => s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket }));

        // each probe that lands before the Deny is enforced writes its own key, never one asserted below
        var attempt = 0;
        await S3PolicyConditionProbes.Until(
            ctx,
            () => S3PolicyConditionProbes.Outcome(() => S3Fidelity.PutWithInlineTags(s3, bucket, $"probe-{++attempt}.txt", "p"u8.ToArray(), ("secret", "1"))),
            r => r.Code != "OK",
            "the tag-key Deny takes effect",
            streak: 3);

        (string? Code, string? Message) DeniedFor(string key) =>
            ("AccessDenied", S3PolicyConditionProbes.DenialMessage(ctx, "s3:PutObject", $"{bucket}/{key}"));

        Task<PutObjectResponse> Vault() => S3Fidelity.PutWithInlineTags(s3, bucket, "vault.txt", "v1"u8.ToArray(), ("secret", "1"));
        var got = await S3Fidelity.ErrorPair(Vault, "expected a refusal, the call returned a response");
        Ensure(
            got == DeniedFor("vault.txt"),
            $"an upload tagged secret=1: expected {S3Fidelity.Repr(DeniedFor("vault.txt"))}, got {S3Fidelity.Repr(got)}");
        var mixed = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutWithInlineTags(s3, bucket, "mixed.txt", "m"u8.ToArray(), ("team", "core"), ("secret", "1")),
            "expected a refusal, the call returned a response");
        Ensure(
            mixed == DeniedFor("mixed.txt"),
            $"an upload tagged team=core and secret=1: expected {S3Fidelity.Repr(DeniedFor("mixed.txt"))}, got {S3Fidelity.Repr(mixed)}");
        foreach (var key in new[] { "vault.txt", "mixed.txt" })
        {
            var gone = await S3Fidelity.HeadError(s3, bucket, key, $"the refused upload {Py.Repr(key)} must store nothing, got ('OK', ...)");
            Ensure(gone == ("404", "Not Found"), $"the refused upload {Py.Repr(key)} must store nothing, got {S3Fidelity.Repr(gone)}");
        }

        await S3Fidelity.PutWithInlineTags(s3, bucket, "ledger.txt", "l1"u8.ToArray(), ("team", "core"));
        var ledger = await TagSet(s3, bucket, "ledger.txt");
        Ensure(
            Py.Equal(ledger, new Dictionary<string, string> { ["team"] = "core" }),
            $"an upload tagged only team=core must be stored with that tag, got {Py.Repr(ledger)}");
        await S3BucketCompare.Put(s3, bucket, "plain.txt", "p1"u8.ToArray());
        var plain = await S3Fidelity.GetBytes(s3, bucket, "plain.txt");
        Ensure(plain.AsSpan().SequenceEqual("p1"u8), $"an untagged upload carries no tag key and must be stored, read {Py.Repr(plain)}");

        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        await S3PolicyConditionProbes.Until(
            ctx, () => S3PolicyConditionProbes.Outcome(Vault), r => r.Code == "OK", "the secret-tagged upload after the policy is removed");
        var restored = await TagSet(s3, bucket, "vault.txt");
        Ensure(
            Py.Equal(restored, new Dictionary<string, string> { ["secret"] = "1" }),
            $"with the policy removed vault.txt must carry secret=1, got {Py.Repr(restored)}");
    }
}
