// Translated from behavioral/s3/check_s3_pab_block_public_policy_rejects_a_public_policy_under_the_upstream_shape.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-block-public-policy-rejects-a-public-policy-under-the-upstream-shape</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabBlockPublicPolicyRejectsAPublicPolicyUnderTheUpstreamShape
{
    /// <summary>
    /// Under the three-member block (BlockPublicAcls omitted, read back as explicit False),
    /// PutBucketPolicy still refuses a Principal "*" policy as AccessDenied and stores nothing; an
    /// account-scoped policy of the same shape is accepted and read back whole.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-block-public-policy-rejects-a-public-policy-under-the-upstream-shape")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-bpp-", _ => { });
        await S3Fidelity.PutPab(s3, bucket, ignoreAcls: true, policy: true, restrict: true);

        var readBack = await S3Fidelity.PabDocument(s3, bucket);
        Ensure(
            S3Fidelity.SamePab(readBack, S3Fidelity.PabDict(false, true, true, true)),
            $"the omitted member must read back as an explicit False, not stay absent; got {Py.Repr(readBack)}");

        var got = await S3Fidelity.ErrorPair(
            () => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = S3Fidelity.PublicReadPolicy(bucket).ToJsonString() }),
            "the call succeeded; real AWS rejects it");
        Ensure(
            got == ("AccessDenied", S3Fidelity.PublicPolicyRefusal(ctx, bucket)),
            $"a public policy under BlockPublicPolicy must be AccessDenied; got {S3Fidelity.Repr(got)}");

        // GetBucketPolicy's NoSuchBucketPolicy, which the .NET SDK answers as an empty success, read off the wire.
        var absent = await S3Fidelity.RawError(ctx, "GET", $"{bucket}?policy");
        Ensure(
            (absent.Code, absent.Message) == ("NoSuchBucketPolicy", "The bucket policy does not exist"),
            $"the refused policy must not have been stored; GetBucketPolicy gave {S3Fidelity.Repr((absent.Code, absent.Message))}");

        var account = ctx.Account;
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = S3Fidelity.AccountReadPolicy(bucket, account).ToJsonString() });
        var stored = await S3Fidelity.StoredPolicy(s3, bucket);
        var want = S3Fidelity.AccountReadPolicy(bucket, account);
        Ensure(
            JsonNode.DeepEquals(stored, want),
            $"the account-scoped control policy must be accepted and read back whole; got {S3Fidelity.ReprJson(stored)}");
    }
}
