// Translated from behavioral/s3/check_enforce_ssl_bucket_policy_round_trips.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.enforce-ssl-bucket-policy-round-trips</summary>
[Category("AwsEvaluationSuite")]
public sealed class EnforceSslBucketPolicyRoundTrips
{
    /// <summary>S3's refusal of a bucket with no policy, as real S3 returns it.</summary>
    private static readonly (string? Code, string? Message) NoSuchBucketPolicy = ("NoSuchBucketPolicy", "The bucket policy does not exist");

    /// <summary>
    /// The enforce-SSL deny policy round-trips statement for statement, with its nested Condition block and
    /// two-element Resource list intact, and deleting it clears it.
    /// </summary>
    [Test]
    [DisplayName("s3.enforce-ssl-bucket-policy-round-trips")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");

        // The .NET SDK answers NoSuchBucketPolicy as an empty success; the refusal is read off the wire.
        var absent = await S3Fidelity.RawError(ctx, "GET", $"{bucket}?policy", "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            (absent.Code, absent.Message) == NoSuchBucketPolicy,
            $"a new bucket has no policy; GetBucketPolicy raised {S3Fidelity.Repr((absent.Code, absent.Message))}");

        var want = S3Fidelity.EnforceSslPolicy(bucket);
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = want.ToJsonString() });
        var got = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(got?["Version"]?.GetValue<string>() == "2012-10-17", $"policy Version read back as {S3Fidelity.ReprJson(got?["Version"])}");
        Ensure(
            JsonNode.DeepEquals(got?["Statement"], want["Statement"]),
            $"the stored policy reads back as {S3Fidelity.ReprJson(got?["Statement"])}, expected {S3Fidelity.ReprJson(want["Statement"])}");

        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        var gone = await S3Fidelity.RawError(ctx, "GET", $"{bucket}?policy", "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            (gone.Code, gone.Message) == NoSuchBucketPolicy,
            $"after DeleteBucketPolicy, GetBucketPolicy must raise NoSuchBucketPolicy; got {S3Fidelity.Repr((gone.Code, gone.Message))}");
    }
}
