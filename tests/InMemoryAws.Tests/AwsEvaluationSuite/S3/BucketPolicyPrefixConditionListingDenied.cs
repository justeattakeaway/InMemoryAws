// Translated from behavioral/s3/check_bucket_policy_prefix_condition_listing_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-policy-prefix-condition-listing-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyPrefixConditionListingDenied
{
    private const string Check = "bucket-policy-prefix-condition-listing-denied";

    /// <summary>
    /// Bounded wait for a bucket-policy change to take effect. No API reports that a policy is being
    /// enforced, so the effect itself is polled.
    /// </summary>
    private static readonly TimeSpan PolicyDeadline = TimeSpan.FromSeconds(60);

    private static readonly (string Code, string? Message) Ok = ("OK", null);

    /// <summary>
    /// A bucket-policy Deny on s3:ListBucket conditioned on s3:prefix blocks one subdirectory's listing and
    /// no other: the decision is computed from the request's own Prefix, not from the bucket as a whole.
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-policy-prefix-condition-listing-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = bucket,
            TagSet = [new Tag { Key = "sim2real:managed", Value = "true" }, new Tag { Key = "sim2real:check", Value = Check }],
        });
        var callerArn = ctx.CallerArn;
        foreach (var key in new[] { "documents/sample.txt", "private/secret.txt" })
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "Hello world!!." });
        }

        Ensure(await ListOutcome(s3, bucket, "private/") == Ok, "with no policy the private listing must succeed");

        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = DenyPrivateListing(bucket).ToJsonString() });
        ctx.OnCleanup(() => s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket }));
        var expectedDeniedMessage =
            $"User: {callerArn} is not authorized to perform: s3:ListBucket on resource: " +
            $"\"arn:aws:s3:::{bucket}\" with an explicit deny in a resource-based policy";
        var (code, message) = await Poll(() => ListOutcome(s3, bucket, "private/"), c => c.Code != "OK", "the prefix Deny takes effect");
        Ensure(code == "AccessDenied", $"listing under the denied prefix raised {Py.Repr(code)}, expected AccessDenied");
        Ensure(message == expectedDeniedMessage, $"expected message {Py.Repr(expectedDeniedMessage)}, got {Py.Repr(message)}");

        var root = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" });
        var prefixes = root.CommonPrefixes ?? [];
        Ensure(
            prefixes.SequenceEqual(["documents/", "private/"]),
            "positive control: the root listing is outside the condition and must still list both " +
            $"subdirectories; got {Py.Repr(prefixes)}");
        Ensure(
            await ListOutcome(s3, bucket, "documents/") == Ok,
            "positive control: a listing under documents/ does not match private/* and must succeed");

        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        var repaired = await Poll(() => ListOutcome(s3, bucket, "private/"), c => c.Code == "OK", "the private listing after the repair");
        Ensure(repaired == Ok, $"after deleting the policy the private listing raised {S3Fidelity.Repr(repaired)}");
    }

    private static JsonObject DenyPrivateListing(string bucket) => new()
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Sid"] = "DenyPrivateSubdirectoryListing",
            ["Effect"] = "Deny",
            ["Principal"] = "*",
            ["Action"] = "s3:ListBucket",
            ["Resource"] = $"arn:aws:s3:::{bucket}",
            ["Condition"] = new JsonObject { ["StringLike"] = new JsonObject { ["s3:prefix"] = "private/*" } },
        }),
    };

    /// <summary><c>_list_outcome(s3, bucket, prefix)</c>: ('OK', None) when the delimited listing under prefix succeeds, else its (code, message).</summary>
    private static async Task<(string Code, string? Message)> ListOutcome(IAmazonS3 s3, string bucket, string prefix)
    {
        var error = await FidelityContext.CaptureError(() => s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = prefix, Delimiter = "/" }));
        return error is null ? Ok : (error.Code ?? "None", error.Message);
    }

    /// <summary><c>_poll(probe, predicate, timeout_s=60, interval_s=2, description=...)</c>.</summary>
    private static Task<(string Code, string? Message)> Poll(
        Func<Task<(string Code, string? Message)>> probe, Func<(string Code, string? Message), bool> predicate, string description) =>
        S3Fidelity.PollUntil(
            probe,
            predicate,
            PolicyDeadline,
            TimeSpan.FromSeconds(2),
            last => $"{description} not met within {PolicyDeadline.TotalSeconds}s. Last result: {S3Fidelity.Repr(last)}");
}
