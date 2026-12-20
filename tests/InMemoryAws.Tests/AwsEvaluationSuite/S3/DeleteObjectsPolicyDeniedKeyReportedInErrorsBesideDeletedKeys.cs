// Translated from behavioral/s3/check_delete_objects_policy_denied_key_reported_in_errors_beside_deleted_keys.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-policy-denied-key-reported-in-errors-beside-deleted-keys</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsPolicyDeniedKeyReportedInErrorsBesideDeletedKeys
{
    private const string Check = "delete-objects-policy-denied-key-reported-in-errors-beside-deleted-keys";
    private const string Guarded = "guarded/";

    /// <summary>'present' when HeadObject finds the key, else the HTTP status it answered.</summary>
    private static async Task<string> HeadCode(IAmazonS3 s3, string bucket, string key) =>
        await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key)) is { } error
            ? ((int)error.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : "present";

    /// <summary>The message with its calling principal (an ARN in the account) and the bucket as placeholders.</summary>
    private static string Neutral(string message, string bucket, string account)
    {
        var at = message.IndexOf(" is not authorized", StringComparison.Ordinal);
        var (head, tail) = at < 0 ? (message, string.Empty) : (message[..at], message[at..]);
        if (head.StartsWith("User: arn:", StringComparison.Ordinal) && head.Contains($":{account}:", StringComparison.Ordinal))
        {
            head = "User: <principal>";
        }

        return (head + tail).Replace($"arn:aws:s3:::{bucket}/", "arn:aws:s3:::<bucket>/", StringComparison.Ordinal);
    }

    /// <summary>(Deleted keys, Errors as (Key, Code, neutral Message)) of one DeleteObjects request.</summary>
    private static async Task<(List<string> Deleted, List<(string? Key, string? Code, string Message)> Errors)> Batch(
        IAmazonS3 s3, string bucket, string account, IEnumerable<string> keys, bool quiet)
    {
        var resp = await S3Fidelity.DeleteKeys(s3, bucket, keys, quiet: quiet);
        var errors = (resp.DeleteErrors ?? []).Select(e => (Key: (string?)e.Key, Code: (string?)e.Code, Message: Neutral(e.Message ?? string.Empty, bucket, account)))
            .OrderBy(e => e.Key, StringComparer.Ordinal).ToList();
        return (S3Fidelity.DeletedKeys(resp), errors);
    }

    private static string Repr(List<(string? Key, string? Code, string Message)> errors) =>
        "[" + string.Join(", ", errors.Select(e => $"({Py.Repr(e.Key)}, {Py.Repr(e.Code)}, {Py.Repr(e.Message)})")) + "]";

    /// <summary>Bounded wait until the deny statement refuses a throwaway key under the guarded prefix.</summary>
    private static async Task WaitDenied(IAmazonS3 s3, string bucket, string account)
    {
        const string probe = Guarded + "probe.txt";
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = probe, ContentBody = "probe" });
            var (_, errors) = await Batch(s3, bucket, account, [probe], quiet: true);
            if (errors.Count > 0)
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
        }

        throw Fail("the bucket policy deny on the guarded prefix never took effect");
    }

    /// <summary>Bounded retry of a verbose delete of the key until the removed deny no longer refuses it.</summary>
    private static async Task<(List<string> Deleted, List<(string? Key, string? Code, string Message)> Errors)> WaitAllowed(
        IAmazonS3 s3, string bucket, string account, string key)
    {
        var errors = new List<(string? Key, string? Code, string Message)>();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            (var deleted, errors) = await Batch(s3, bucket, account, [key], quiet: false);
            if (errors.Count == 0)
            {
                return (deleted, errors);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
        }

        throw Fail($"{Py.Repr(key)} was still refused after the bucket policy was removed: {Repr(errors)}");
    }

    /// <summary>
    /// A key a bucket policy denies comes back in Errors as AccessDenied while the other keys,
    /// a missing one included, come back Deleted; quiet mode returns only the error entry.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-policy-denied-key-reported-in-errors-beside-deleted-keys")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mdel-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string kept = Guarded + "ledger.txt";
        const string first = "open/first.txt", second = "open/second.txt", missing = "open/never-written.txt";
        foreach (var key in new[] { kept, first, second, Guarded + "probe.txt" })
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Encoding.UTF8.GetBytes($"body of {key}")) });
        }

        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "KeepGuardedPrefix",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "s3:DeleteObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/{Guarded}*",
            }),
        };
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy.ToJsonString() });
        ctx.OnCleanup(() => s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket }));
        await WaitDenied(s3, bucket, ctx.Account);

        var refusal = (kept, "AccessDenied",
            "User: <principal> is not authorized to perform: s3:DeleteObject on resource: " +
            "\"arn:aws:s3:::<bucket>/guarded/ledger.txt\" with an explicit deny in a resource-based policy");
        var (deleted, errors) = await Batch(s3, bucket, ctx.Account, [first, missing, kept], quiet: false);
        List<string> wantDeleted = [.. new[] { first, missing }.Order(StringComparer.Ordinal)];
        Ensure(deleted.SequenceEqual(wantDeleted), $"verbose mode must report the live key and the never-written key as Deleted, got {Py.Repr(deleted)}");
        Ensure(errors.Count == 1 && errors[0] == refusal, $"the denied key must be the one Errors entry, an explicit-deny AccessDenied; got {Repr(errors)}");
        Ensure(await HeadCode(s3, bucket, kept) == "present", "the refused key must still exist");
        Ensure(await HeadCode(s3, bucket, first) == "404", "the key reported Deleted must be gone");

        (deleted, errors) = await Batch(s3, bucket, ctx.Account, [second, kept], quiet: true);
        Ensure(deleted.Count == 0, $"quiet mode must not list successful deletes, got {Py.Repr(deleted)}");
        Ensure(errors.Count == 1 && errors[0] == refusal, $"quiet mode must still return the denied key's error entry; got {Repr(errors)}");
        Ensure(await HeadCode(s3, bucket, second) == "404", "the key quiet mode deleted without reporting must be gone");
        Ensure(await HeadCode(s3, bucket, kept) == "present", "the key refused in quiet mode must still exist");

        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        (deleted, _) = await WaitAllowed(s3, bucket, ctx.Account, kept);
        Ensure(deleted.SequenceEqual([kept]), $"with the deny removed the same key must be Deleted, got {Py.Repr(deleted)}");
        Ensure(await HeadCode(s3, bucket, kept) == "404", "the key deleted after the restore must be gone");
    }
}
