// Translated from behavioral/s3/check_bucket_policy_size_limit_ignores_whitespace_and_rejects_an_oversized_document.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-policy-size-limit-ignores-whitespace-and-rejects-an-oversized-document</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicySizeLimitIgnoresWhitespaceAndRejectsAnOversizedDocument
{
    private const string Check = "bucket-policy-size-limit-ignores-whitespace-and-rejects-an-oversized-document";
    private const int Limit = 20480;

    private static readonly (string? Code, string? Message) TooLarge =
        ("MalformedPolicy", $"Normalized policy document exceeds the maximum allowed size of {Limit} bytes");

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, IndentSize = 4 };

    /// <summary>
    /// PutBucketPolicy measures its size limit on the normalized document, not the bytes sent: a
    /// pretty-printed policy over 25 KB that is 20000 bytes compact is stored, and a 21504-byte compact one
    /// is refused as over the normalized limit, leaving the stored policy unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-policy-size-limit-ignores-whitespace-and-rejects-an-oversized-document")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-polsize-", Check);

        var oversized = PolicyOf(ctx.Account, bucket, 21 * 1024).ToJsonString();
        var fitting = PolicyOf(ctx.Account, bucket, 20000);
        var indented = fitting.ToJsonString(Indented);
        Ensure(Encoding.UTF8.GetByteCount(indented) > 25 * 1024, $"the indented policy is {indented.Length} bytes");

        // A compact 21 KB document on a bucket with no policy: refused, and still no policy.
        var got = await S3Fidelity.ErrorPair(
            () => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = oversized }),
            "the call was expected to be refused");
        Ensure(got == TooLarge, $"a {oversized.Length}-byte compact policy was answered with {S3Fidelity.Repr(got)}");

        // The .NET SDK answers NoSuchBucketPolicy as an empty success; the refusal is read off the wire.
        var absent = await S3Fidelity.RawError(ctx, "GET", $"{bucket}?policy", "the call was expected to be refused");
        Ensure(
            (absent.Code, absent.Message) == ("NoSuchBucketPolicy", "The bucket policy does not exist"),
            $"after the refused put, GetBucketPolicy answered {S3Fidelity.Repr((absent.Code, absent.Message))}");

        // Over 25 KB as sent, but 20000 bytes without its whitespace: stored.
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = indented });
        ctx.OnCleanup(async () =>
        {
            try
            {
                await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
            }
            catch (AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchBucket")
            {
            }
        });
        var stored = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(stored, fitting), "the stored policy is not the indented document that was sent");

        // The oversized document again, now that a policy exists: refused, the stored one untouched.
        got = await S3Fidelity.ErrorPair(
            () => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = oversized }),
            "the call was expected to be refused");
        Ensure(got == TooLarge, $"a {oversized.Length}-byte compact replacement was answered with {S3Fidelity.Repr(got)}");
        var kept = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(kept, fitting), "the refused replacement changed the stored policy");
    }

    /// <summary>
    /// <c>_policy_of(account, bucket, compact_bytes)</c>: a policy whose whitespace-free JSON is exactly
    /// <paramref name="compactBytes"/> long, granting only this account's root GetObject on padding
    /// prefixes nobody writes to.
    /// </summary>
    private static JsonObject PolicyOf(string account, string bucket, int compactBytes)
    {
        var resources = new JsonArray();
        var doc = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "PaddedGrant",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = "s3:GetObject",
                ["Resource"] = resources,
            }),
        };
        int Size() => Encoding.UTF8.GetByteCount(doc.ToJsonString());

        // Each resource adds at most 89 bytes (a 63-character bucket name plus quotes and a comma), so
        // stopping at 128 bytes short leaves a positive remainder that the last resource pads out.
        var n = 0;
        while (Size() < compactBytes - 128)
        {
            resources.Add($"arn:aws:s3:::{bucket}/pad{n:D4}/*");
            n++;
        }

        var shortBy = compactBytes - Size();
        Ensure(shortBy > 0, $"the padding overshot {compactBytes} bytes by {-shortBy}");
        resources[^1] = $"arn:aws:s3:::{bucket}/pad{n - 1:D4}{new string('q', shortBy)}/*";
        Ensure(Size() == compactBytes, $"built a {Size()}-byte policy, wanted {compactBytes}");
        return doc;
    }
}
