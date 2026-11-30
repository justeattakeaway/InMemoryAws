// Translated from behavioral/s3/check_s3_pab_policy_status_without_a_policy_rejected_no_such_bucket_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-policy-status-without-a-policy-rejected-no-such-bucket-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabPolicyStatusWithoutAPolicyRejectedNoSuchBucketPolicy
{
    /// <summary>
    /// GetBucketPolicyStatus distinguishes no policy, a private policy, and policy removal. A
    /// policy-less bucket raises NoSuchBucketPolicy; an account-scoped policy answers IsPublic False;
    /// deleting that policy returns the bucket to NoSuchBucketPolicy.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-policy-status-without-a-policy-rejected-no-such-bucket-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-nopol-", _ => { });
        (string?, string?) noPolicy = ("NoSuchBucketPolicy", "The bucket policy does not exist");

        var got = await S3Fidelity.ErrorPair(
            () => s3.GetBucketPolicyStatusAsync(new GetBucketPolicyStatusRequest { BucketName = bucket }),
            "the call succeeded; real AWS rejects it");
        Ensure(got == noPolicy, $"GetBucketPolicyStatus on a bucket with no policy must raise {S3Fidelity.Repr(noPolicy)}; got {S3Fidelity.Repr(got)}");

        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = S3Fidelity.AccountReadPolicy(bucket, ctx.Account).ToJsonString() });
        var isPublic = await S3Fidelity.PolicyIsPublic(s3, bucket);
        Ensure(isPublic == false, $"with an account-scoped policy in place the status must be IsPublic False; got {{'IsPublic': {Py.Repr(isPublic)}}}");

        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        var gotAfterDelete = await S3Fidelity.ErrorPair(
            () => s3.GetBucketPolicyStatusAsync(new GetBucketPolicyStatusRequest { BucketName = bucket }),
            "the call succeeded; real AWS rejects it");
        Ensure(
            gotAfterDelete == noPolicy,
            $"deleting the policy must return the bucket to {S3Fidelity.Repr(noPolicy)}; got {S3Fidelity.Repr(gotAfterDelete)}");
    }
}
