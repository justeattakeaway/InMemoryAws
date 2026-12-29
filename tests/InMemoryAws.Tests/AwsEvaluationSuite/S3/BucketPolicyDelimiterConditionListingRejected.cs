// Translated from behavioral/s3/check_bucket_policy_delimiter_condition_listing_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-policy-delimiter-condition-listing-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyDelimiterConditionListingRejected
{
    private const string Check = "bucket-policy-delimiter-condition-listing-rejected";
    private static readonly string[] Keys = ["alpha-one.txt", "alpha-two.txt", "beta/inner.txt", "gamma.txt"];

    /// <summary><c>_grouped(page) == (prefixes, keys)</c>: the page's sorted CommonPrefixes and sorted Contents keys.</summary>
    private static bool Grouped(ListObjectsV2Response page, string[] prefixes, string[] keys) =>
        S3Fidelity.SortedPrefixes(page).SequenceEqual(prefixes) && S3Fidelity.SortedKeys(page).SequenceEqual(keys);

    private static string Repr(ListObjectsV2Response page) => $"({Py.Repr(S3Fidelity.SortedPrefixes(page))}, {Py.Repr(S3Fidelity.SortedKeys(page))})";

    /// <summary>
    /// A bucket-policy Deny on s3:ListBucket keyed on s3:delimiter refuses a listing that groups by
    /// the named delimiter with AccessDenied, while a listing with another delimiter or none still runs.
    /// Reference: https://docs.aws.amazon.com/service-authorization/latest/reference/list_s3.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-policy-delimiter-condition-listing-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-delim-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        foreach (var key in Keys)
        {
            await S3BucketCompare.Put(s3, bucket, key, Encoding.UTF8.GetBytes(key));
        }

        Task<ListObjectsV2Response> ByDash() => s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "-" });
        var before = await ByDash();
        Ensure(
            Grouped(before, ["alpha-"], ["beta/inner.txt", "gamma.txt"]),
            $"with no policy a '-' listing must group the alpha- keys, got {Repr(before)}");

        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = S3PolicyConditionProbes.DenyPolicy(
                ctx,
                "DenyDashGroupedListing",
                "s3:ListBucket",
                bucket,
                new JsonObject { ["StringEquals"] = new JsonObject { ["s3:delimiter"] = "-" } }),
        });
        ctx.OnCleanup(() => s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket }));

        await S3PolicyConditionProbes.Until(
            ctx, () => S3PolicyConditionProbes.Outcome(ByDash), r => r.Code != "OK", "the delimiter Deny takes effect", streak: 3);
        var want = ("AccessDenied", S3PolicyConditionProbes.DenialMessage(ctx, "s3:ListBucket", bucket));
        var got = await S3Fidelity.ErrorPair(ByDash, "expected a refusal, the call returned a response");
        Ensure(got == want, $"a '-' delimited listing under the Deny: expected {S3Fidelity.Repr(want)}, got {S3Fidelity.Repr(got)}");

        var slash = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" });
        Ensure(
            Grouped(slash, ["beta/"], ["alpha-one.txt", "alpha-two.txt", "gamma.txt"]),
            $"a '/' delimited listing is outside the condition and must group beta/, got {Repr(slash)}");
        var flat = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket });
        Ensure(
            Grouped(flat, [], [.. Keys.Order(StringComparer.Ordinal)]),
            $"a listing with no delimiter must still return every key, got {Repr(flat)}");

        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        var after = await S3PolicyConditionProbes.Until(
            ctx, () => S3PolicyConditionProbes.Outcome(ByDash), r => r.Code == "OK", "the '-' listing after the policy is removed");
        Ensure(
            Grouped(after.Result!, ["alpha-"], ["beta/inner.txt", "gamma.txt"]),
            $"with the policy removed the '-' listing must group alpha- again, got {Repr(after.Result!)}");
    }
}
