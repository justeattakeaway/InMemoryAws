// Translated from behavioral/s3/check_bucket_policy_storage_class_condition_put_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-policy-storage-class-condition-put-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyStorageClassConditionPutDenied
{
    private const string Check = "bucket-policy-storage-class-condition-put-denied";

    // A bucket policy change is enforced some seconds after the call returns; no API reports when,
    // so the dependent request is retried with a backoff.
    private const int Attempts = 10;
    private const double PauseSeconds = 2.0;
    private const string BlockedClass = "ONEZONE_IA";
    private const string NeighbourClass = "STANDARD_IA";

    private static Task Backoff(int n) => FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(PauseSeconds * Math.Pow(2, n), 16.0)));

    private static Task<PutObjectResponse> PutAs(IAmazonS3 s3, string bucket, string key, byte[] body, string storageClass) =>
        S3BucketCompare.Put(s3, bucket, key, body, r => r.StorageClass = storageClass);

    /// <summary><c>_put_until_refused(s3, bucket, key)</c>: (code, message) of the first refused ONEZONE_IA put; an accepted one is undone and retried.</summary>
    private static async Task<(string? Code, string? Message)> PutUntilRefused(IAmazonS3 s3, string bucket, string key)
    {
        for (var n = 0; n < Attempts; n++)
        {
            if (await FidelityContext.CaptureError(() => PutAs(s3, bucket, key, "blocked"u8.ToArray(), BlockedClass)) is { } error)
            {
                return (error.Code, error.Message);
            }

            await s3.DeleteObjectAsync(bucket, key);
            await Backoff(n);
        }

        throw Fail($"{Attempts} puts with StorageClass={BlockedClass} were all accepted under a Deny conditioned on s3:x-amz-storage-class");
    }

    /// <summary><c>_put_until_accepted(s3, bucket, key)</c>: puts until the ONEZONE_IA put is accepted, once the Deny is gone.</summary>
    private static async Task PutUntilAccepted(IAmazonS3 s3, string bucket, string key)
    {
        AwsError? last = null;
        for (var n = 0; n < Attempts; n++)
        {
            last = await FidelityContext.CaptureError(() => PutAs(s3, bucket, key, "allowed"u8.ToArray(), BlockedClass));
            if (last is null)
            {
                return;
            }

            if (last.Code != "AccessDenied")
            {
                throw last.Exception;
            }

            await Backoff(n);
        }

        throw Fail($"the put stayed refused after the policy was deleted: {last}");
    }

    /// <summary>
    /// A bucket-policy Deny on s3:PutObject keyed on s3:x-amz-storage-class refuses only the named
    /// class: a put asking for STANDARD_IA or no class is stored, a ONEZONE_IA put is AccessDenied.
    /// Reference: https://docs.aws.amazon.com/service-authorization/latest/reference/list_s3.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-policy-storage-class-condition-put-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scls-");
        ctx.OnCleanup(() => s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket }));
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = S3PolicyConditionProbes.DenyPolicy(
                ctx,
                "NoOneZoneUploads",
                "s3:PutObject",
                $"{bucket}/*",
                new JsonObject { ["StringEquals"] = new JsonObject { ["s3:x-amz-storage-class"] = BlockedClass } }),
        });

        const string deniedKey = "archive/onezone.bin";
        var refused = await PutUntilRefused(s3, bucket, deniedKey);
        var expected = ("AccessDenied", S3PolicyConditionProbes.DenialMessage(ctx, "s3:PutObject", $"{bucket}/{deniedKey}"));
        Ensure(refused == expected, $"a ONEZONE_IA put answered {S3Fidelity.Repr(refused)}, expected {S3Fidelity.Repr(expected)}");
        var absent = await S3Fidelity.HeadObjectHttpStatus(s3, bucket, deniedKey);
        Ensure(absent == 404, $"the refused put left an object behind: HeadObject answered {absent}");

        const string neighbourKey = "archive/standard-ia.bin";
        await PutAs(s3, bucket, neighbourKey, "neighbour"u8.ToArray(), NeighbourClass);
        var stored = await s3.GetObjectMetadataAsync(bucket, neighbourKey);
        Ensure(
            stored.StorageClass?.Value == NeighbourClass,
            "the STANDARD_IA put is outside the condition and must be stored in that class; " +
            $"HeadObject reported {Py.Repr(stored.StorageClass?.Value)}");

        const string plainKey = "archive/default.bin";
        await S3BucketCompare.Put(s3, bucket, plainKey, "plain"u8.ToArray());
        var plain = await S3Fidelity.RawObject(ctx, HttpMethod.Head, bucket, plainKey);
        Ensure(plain.Status == 200, $"HeadObject of {Py.Repr(plainKey)} answered {plain.Status}");
        Ensure(
            plain.Header("x-amz-storage-class") is null,
            "a put with no storage-class header is STANDARD, which HeadObject omits; got " +
            $"{Py.Repr(plain.Header("x-amz-storage-class"))}");

        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        await PutUntilAccepted(s3, bucket, deniedKey);
        var restored = await s3.GetObjectMetadataAsync(bucket, deniedKey);
        Ensure(
            restored.StorageClass?.Value == BlockedClass,
            "with the Deny removed the ONEZONE_IA put must be stored in that class; HeadObject " +
            $"reported {Py.Repr(restored.StorageClass?.Value)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, deniedKey);
        Ensure(body.AsSpan().SequenceEqual("allowed"u8), $"the restored object reads back {Py.Repr(body)}, expected b'allowed'");
    }
}
