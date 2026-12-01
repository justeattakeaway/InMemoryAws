// Translated from behavioral/s3/check_head_object_missing_key_answers_forbidden_without_list_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.head-object-missing-key-answers-forbidden-without-list-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class HeadObjectMissingKeyAnswersForbiddenWithoutListBucketRejected
{
    private const string PresentKey = "inventory/present.txt";
    private const string AbsentKey = "inventory/absent.txt";
    private static readonly byte[] PresentBody = "head-me"u8.ToArray();

    /// <summary>
    /// HEAD of a missing key is 404 Not Found while the caller may list the bucket and 403
    /// Forbidden once s3:ListBucket is denied, so a missing key is not revealed; a present key
    /// still answers 200, and lifting the deny restores the 404.
    /// </summary>
    [Test]
    [DisplayName("s3.head-object-missing-key-answers-forbidden-without-list-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-headperm-");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = PresentKey, InputStream = new MemoryStream(PresentBody) });

        // Positive control: with list permission the missing key is reported as not found.
        var head = await s3.GetObjectMetadataAsync(bucket, PresentKey);
        Ensure(head.ContentLength == PresentBody.Length, $"HEAD of the present key: ContentLength {Py.Repr(head.ContentLength)}");
        var missing = await S3Fidelity.HeadError(s3, bucket, AbsentKey, "expected a refusal, but the call succeeded");
        Ensure(missing == ("404", "Not Found"), $"HEAD of the missing key with ListBucket: {S3Fidelity.Repr(missing)}");

        // Break exactly one thing: deny s3:ListBucket on this bucket to this account's principals.
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray
            {
                new JsonObject
                {
                    ["Sid"] = "DenyListing",
                    ["Effect"] = "Deny",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                    ["Action"] = "s3:ListBucket",
                    ["Resource"] = $"arn:aws:s3:::{bucket}",
                },
            },
        };
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy.ToJsonString() });
        ctx.OnCleanup(() => s3.DeleteBucketPolicyAsync(bucket));
        var stored = JsonNode.Parse((await s3.GetBucketPolicyAsync(new GetBucketPolicyRequest { BucketName = bucket })).Policy)!;
        var actions = stored["Statement"]!.AsArray().Select(st => st?["Action"]?.ToJsonString()).ToList();
        Ensure(actions.SequenceEqual([JsonSerializer.Serialize("s3:ListBucket")]), $"stored bucket policy actions: {string.Join(", ", actions)}");

        await AwaitHeadStatus(ctx, s3, bucket, AbsentKey, 403);
        var hidden = await S3Fidelity.HeadError(s3, bucket, AbsentKey, "expected a refusal, but the call succeeded");
        Ensure(hidden == ("403", "Forbidden"), $"HEAD of the missing key without ListBucket: {S3Fidelity.Repr(hidden)}");

        // The deny withholds only existence information: the present key is still readable.
        var still = await s3.GetObjectMetadataAsync(bucket, PresentKey);
        Ensure(still.ETag == head.ETag, $"HEAD of the present key under the deny: ETag {Py.Repr(still.ETag)}, was {Py.Repr(head.ETag)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, PresentKey);
        Ensure(body.SequenceEqual(PresentBody), $"GET of the present key under the deny returned {Py.Repr(body)}");

        // Restore: with the deny lifted, the identical HEAD is a 404 again and listing works.
        await s3.DeleteBucketPolicyAsync(bucket);
        await AwaitHeadStatus(ctx, s3, bucket, AbsentKey, 404);
        var again = await S3Fidelity.HeadError(s3, bucket, AbsentKey, "expected a refusal, but the call succeeded");
        Ensure(again == ("404", "Not Found"), $"HEAD of the missing key after the restore: {S3Fidelity.Repr(again)}");
        var keys = S3Listing.Keys(await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket }));
        Ensure(keys.SequenceEqual([PresentKey]), $"listing after the restore: {Py.Repr(keys)}");
    }

    private static async Task<int> HeadStatus(IAmazonS3 s3, string bucket, string key)
    {
        var error = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key));
        return error is null ? 200 : (int)error.StatusCode;
    }

    /// <summary><c>_await_head_status(ctx, s3, bucket, key, want)</c>: re-reads HEAD until it answers <paramref name="want"/>.</summary>
    private static async Task AwaitHeadStatus(FidelityContext ctx, IAmazonS3 s3, string bucket, string key, int want)
    {
        var clock = FidelityTime.StartNew();
        var deadline = Math.Min(30.0, Math.Max(10.0, ctx.TimeLeftSeconds - 30.0));
        int? seen = null;
        for (var i = 0; i < 15; i++)
        {
            seen = await HeadStatus(s3, bucket, key);
            if (seen == want || clock.Elapsed.TotalSeconds > deadline)
            {
                break;
            }

            await ctx.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(seen == want, $"HEAD {Py.Repr(key)} answered {Py.Repr(seen)}, never {want} after the policy change");
    }
}
