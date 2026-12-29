// Translated from behavioral/s3/check_batch_delete_under_if_match_policy_denies_only_unconditional_entries.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.batch-delete-under-if-match-policy-denies-only-unconditional-entries</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchDeleteUnderIfMatchPolicyDeniesOnlyUnconditionalEntries
{
    private const string Check = "batch-delete-under-if-match-policy-denies-only-unconditional-entries";

    /// <summary><c>_head_status(s3, bucket, key)</c>: the object's ETag when HeadObject finds it, else the HTTP status of the refusal.</summary>
    private static async Task<object?> HeadStatus(IAmazonS3 s3, string bucket, string key)
    {
        var (head, error) = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(bucket, key));
        return error is null ? head!.ETag : (int)error.StatusCode;
    }

    /// <summary><c>_denial(caller, partition, bucket, key)</c>: the explicit-deny message S3 gives the caller for an unconditional delete of the key.</summary>
    private static string Denial(FidelityContext ctx, string bucket, string key) =>
        S3PolicyConditionProbes.DenialMessage(ctx, "s3:DeleteObject", $"{bucket}/{key}");

    /// <summary><c>(ctx.time_left() or 900.0) &lt; 60</c>.</summary>
    private static bool OutOfTime(FidelityContext ctx) => ctx.TimeLeftSeconds is > 0 and < 60;

    /// <summary><c>_wait_for_deny(...)</c>: until the new policy is enforced, an unconditional delete of a scratch key still lands.</summary>
    private static async Task WaitForDeny(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        const string probe = "scratch/probe.txt";
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await S3BucketCompare.Put(s3, bucket, probe, "probe"u8.ToArray());
            if (await FidelityContext.CaptureError(() => s3.DeleteObjectAsync(bucket, probe)) is { } error)
            {
                var got = (error.Code, error.Message);
                var want = ("AccessDenied", Denial(ctx, bucket, probe));
                Ensure(got == want, $"unconditional DeleteObject refused with {S3Fidelity.Repr(got)}, not {S3Fidelity.Repr(want)}");
                return;
            }

            if (OutOfTime(ctx))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * (attempt + 1), 8.0)));
        }

        throw Fail("an unconditional DeleteObject still succeeded after the deny policy");
    }

    /// <summary>
    /// Under a bucket policy denying DeleteObject without if-match, one DeleteObjects call refuses
    /// only its entries that carry no ETag (AccessDenied per key) and deletes the ETag and * entries.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/conditional-delete-enforce.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/conditional-deletes.html
    /// </summary>
    [Test]
    [DisplayName("s3.batch-delete-under-if-match-policy-denies-only-unconditional-entries")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var caller = ctx.CallerArn;
        var shape = Regex.Match(
            caller,
            $@"\Aarn:(aws(?:-[a-z]+)*):(?:iam|sts)::{Regex.Escape(ctx.Account)}:(?:user|role|assumed-role|root)(?:/.+)?\z",
            RegexOptions.None,
            TimeSpan.FromSeconds(1));
        Ensure(shape.Success, $"GetCallerIdentity Arn has an unexpected shape: {Py.Repr(caller)}");
        var partition = shape.Groups[1].Value;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ifmatch-batch-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var etags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, body) in new[] { ("plain.txt", "no condition"), ("tagged.txt", "exact etag"), ("any.txt", "star etag") })
        {
            etags[key] = (await S3BucketCompare.Put(s3, bucket, key, System.Text.Encoding.UTF8.GetBytes(body))).ETag;
        }

        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "RefuseDeletesWithoutIfMatch",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = ctx.Account },
                ["Action"] = "s3:DeleteObject",
                ["Resource"] = $"arn:{partition}:s3:::{bucket}/*",
                ["Condition"] = new JsonObject { ["Null"] = new JsonObject { ["s3:if-match"] = "true" } },
            }),
        };
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy.ToJsonString() });
        ctx.OnCleanup(() => s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket }));
        await WaitForDeny(ctx, s3, bucket);

        var resp = await S3Fidelity.DeleteObjectsAnswer(
            s3,
            bucket,
            new KeyVersion { Key = "plain.txt" },
            new KeyVersion { Key = "tagged.txt", ETag = etags["tagged.txt"] },
            new KeyVersion { Key = "any.txt", ETag = "*" });
        var deleted = S3Fidelity.DeletedKeys(resp);
        Ensure(deleted.SequenceEqual(["any.txt", "tagged.txt"]), $"Deleted holds {Py.Repr(deleted)}");
        var errors = S3Fidelity.DeleteErrors(resp);
        List<(string?, string?, string?)> wantErrors = [("plain.txt", "AccessDenied", Denial(ctx, bucket, "plain.txt"))];
        Ensure(errors.SequenceEqual(wantErrors), $"Errors holds {Py.Repr(errors)}, expected {Py.Repr(wantErrors)}");

        var after = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var key in etags.Keys)
        {
            after[key] = await HeadStatus(s3, bucket, key);
        }

        var wantAfter = new Dictionary<string, object?> { ["plain.txt"] = etags["plain.txt"], ["tagged.txt"] = 404, ["any.txt"] = 404 };
        Ensure(Py.Equal(after, wantAfter), $"HeadObject after the batch: {Py.Repr(after)}, expected {Py.Repr(wantAfter)}");

        // With the policy removed, the identical unconditional entry is deleted.
        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        List<string> outcomeDeleted = [];
        List<string?> outcomeErrors = [];
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var retry = await S3Fidelity.DeleteObjectsAnswer(s3, bucket, new KeyVersion { Key = "plain.txt" });
            outcomeDeleted = S3Fidelity.DeletedKeys(retry);
            outcomeErrors = [.. S3Fidelity.DeleteErrors(retry).Select(e => e.Code)];
            if (outcomeDeleted.Count > 0 || !outcomeErrors.SequenceEqual(["AccessDenied"]) || OutOfTime(ctx))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * (attempt + 1), 8.0)));
        }

        Ensure(
            outcomeDeleted.SequenceEqual(["plain.txt"]) && outcomeErrors.Count == 0,
            $"unconditional delete after the policy: ({Py.Repr(outcomeDeleted)}, {Py.Repr(outcomeErrors)})");
        var gone = await HeadStatus(s3, bucket, "plain.txt");
        Ensure(gone is 404, $"plain.txt after its delete: HeadObject answered {Py.Repr(gone)}");
    }
}
