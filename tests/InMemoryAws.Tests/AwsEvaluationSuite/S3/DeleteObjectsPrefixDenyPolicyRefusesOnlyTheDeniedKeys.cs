// Translated from behavioral/s3/check_delete_objects_prefix_deny_policy_refuses_only_the_denied_keys.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Net;
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-prefix-deny-policy-refuses-only-the-denied-keys</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsPrefixDenyPolicyRefusesOnlyTheDeniedKeys
{
    private const string Check = "delete-objects-prefix-deny-policy-refuses-only-the-denied-keys";
    private const string Guarded = "locked/";
    private const string OpenUnwritten = "free/absent.txt";
    private const string Sentinel = "locked/sentinel.bin";

    private static readonly (string Key, byte[] Body)[] OpenWritten =
    [
        ("free/one.txt", "first open payload"u8.ToArray()),
        ("free/two.txt", "second open payload"u8.ToArray()),
    ];

    private static readonly (string Key, byte[] Body)[] GuardedWritten =
    [
        ("locked/three.txt", "third guarded payload"u8.ToArray()),
        ("locked/four.txt", "fourth guarded payload"u8.ToArray()),
    ];

    private static string Sorted(IEnumerable<string?> keys) => Py.Repr(keys.Order(StringComparer.Ordinal).ToList());

    private static (HashSet<string> Deleted, List<DeleteError> Refused) Outcome(DeleteObjectsResponse resp) =>
        ([.. (resp.DeletedObjects ?? []).Select(d => d.Key)], resp.DeleteErrors ?? []);

    /// <summary>Exactly the wanted keys are refused, each AccessDenied for a resource-policy explicit deny.</summary>
    private static void AssertDenied(List<DeleteError> refused, IReadOnlyCollection<string> wantKeys, string what)
    {
        var gotKeys = refused.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        Ensure(gotKeys.SetEquals(wantKeys), $"{what}: Errors named {Sorted(gotKeys)}, expected {Sorted(wantKeys)}");
        foreach (var entry in refused)
        {
            var (key, code, msg) = (entry.Key, entry.Code, entry.Message ?? string.Empty);
            Ensure(code == "AccessDenied", $"{what}: refused key {Py.Repr(key)} carried code {Py.Repr(code)}, expected 'AccessDenied'");

            // The message names the caller and the object between these two fixed ends.
            Ensure(msg.StartsWith("User: ", StringComparison.Ordinal), $"{what}: refused key {Py.Repr(key)} has a {msg.Length}-character message not starting 'User: '");
            Ensure(
                msg.EndsWith(" with an explicit deny in a resource-based policy", StringComparison.Ordinal),
                $"{what}: refused key {Py.Repr(key)} has a {msg.Length}-character message not ending ' with an explicit deny in a resource-based policy'");
        }
    }

    private static async Task<HashSet<string>> Keys(IAmazonS3 s3, string bucket) =>
        [.. await S3CoreFidelity.ListAllKeys(s3, bucket)];

    private static async Task<string> HeadStatus(IAmazonS3 s3, string bucket, string key) =>
        await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key)) is { } error ? S3Fidelity.HeadError(error).Code : "200";

    /// <summary>
    /// A bucket policy denying s3:DeleteObject under one prefix makes a 200 DeleteObjects refuse only
    /// those keys, each in Errors with AccessDenied, while the other keys are deleted in the same batch.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-prefix-deny-policy-refuses-only-the-denied-keys")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-delpfx-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        foreach (var (key, body) in OpenWritten.Concat(GuardedWritten))
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });
        }

        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "NoDeleteUnderLockedPrefix",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "s3:DeleteObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/{Guarded}*",
            }),
        };
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy.ToJsonString() });
        ctx.OnCleanup(() => s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket }));

        // A bucket policy takes effect eventually; a sentinel under the prefix shows when it bites.
        var refused = new List<DeleteError>();
        for (var i = 0; i < 10; i++)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Sentinel, ContentBody = "sentinel" });
            (_, refused) = Outcome(await S3Fidelity.DeleteKeys(s3, bucket, [Sentinel]));
            if (refused.Count > 0)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        AssertDenied(refused, [Sentinel], "the sentinel after 10 attempts");

        string[] batch = [.. OpenWritten.Select(o => o.Key), OpenUnwritten, .. GuardedWritten.Select(g => g.Key)];
        var resp = await S3Fidelity.DeleteKeys(s3, bucket, batch);
        var status = resp.HttpStatusCode;
        Ensure(status == HttpStatusCode.OK, $"a batch with refused entries must still answer 200, got {(int)status}");
        (var deleted, refused) = Outcome(resp);
        HashSet<string> wantDeleted = [.. OpenWritten.Select(o => o.Key), OpenUnwritten];
        Ensure(deleted.SetEquals(wantDeleted), $"Deleted held {Sorted(deleted)}, expected {Sorted(wantDeleted)}");
        AssertDenied(refused, [.. GuardedWritten.Select(g => g.Key)], "the mixed batch");
        var remaining = await Keys(s3, bucket);
        HashSet<string> wantRemaining = [.. GuardedWritten.Select(g => g.Key), Sentinel];
        Ensure(remaining.SetEquals(wantRemaining), $"after the batch the bucket lists {Sorted(remaining)}, expected {Sorted(wantRemaining)}");
        foreach (var (key, _) in OpenWritten)
        {
            var got = await HeadStatus(s3, bucket, key);
            Ensure(got == "404", $"deleted key {Py.Repr(key)} must read 404, got {Py.Repr(got)}");
        }

        foreach (var (key, body) in GuardedWritten)
        {
            var got = await S3Fidelity.GetBytes(s3, bucket, key);
            Ensure(got.SequenceEqual(body), $"refused key {Py.Repr(key)} must keep its bytes; read {Py.Repr(got)}, wrote {Py.Repr(body)}");
        }

        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        string[] retry = [.. GuardedWritten.Select(g => g.Key), Sentinel];
        for (var i = 0; i < 10; i++)
        {
            (deleted, refused) = Outcome(await S3Fidelity.DeleteKeys(s3, bucket, retry));
            if (refused.Count == 0)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var leftRefused = "[" + string.Join(", ", refused.Select(e => $"({Py.Repr(e.Key)}, {Py.Repr(e.Code)})").Order(StringComparer.Ordinal)) + "]";
        Ensure(refused.Count == 0, $"with the policy removed the same entries were still refused: {leftRefused}");
        HashSet<string> wantFreed = [.. GuardedWritten.Select(g => g.Key), Sentinel];
        Ensure(deleted.SetEquals(wantFreed), $"the retried batch deleted {Sorted(deleted)}, expected {Sorted(wantFreed)}");
        var left = await Keys(s3, bucket);
        Ensure(left.Count == 0, $"the bucket still lists {Sorted(left)} after every entry was deleted");
    }
}
