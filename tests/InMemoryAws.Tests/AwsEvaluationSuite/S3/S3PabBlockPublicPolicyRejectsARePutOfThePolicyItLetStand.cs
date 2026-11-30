// Translated from behavioral/s3/check_s3_pab_block_public_policy_rejects_a_re_put_of_the_policy_it_let_stand.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-block-public-policy-rejects-a-re-put-of-the-policy-it-let-stand</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabBlockPublicPolicyRejectsARePutOfThePolicyItLetStand
{
    /// <summary>
    /// BlockPublicPolicy lets an existing public policy stand but refuses a re-write of the same
    /// policy with AccessDenied and S3's message, leaving the stored policy unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-block-public-policy-rejects-a-re-put-of-the-policy-it-let-stand")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-reput-", _ => { });
        // S3 counts a grant conditioned on aws:Referer as public; the per-run secret keeps it unusable.
        var policy = S3Fidelity.PublicReadPolicy(bucket, S3Fidelity.TokenUrlSafe()).ToJsonString();
        await S3Fidelity.PutPab(s3, bucket, acls: true, ignoreAcls: true, policy: false, restrict: true);
        await S3Fidelity.PollFor(
            () => S3Fidelity.Outcome(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy })),
            o => o == S3Fidelity.Ok,
            "the public policy is accepted while BlockPublicPolicy is off");

        await S3Fidelity.PutPab(s3, bucket, acls: true, ignoreAcls: true, policy: true, restrict: true);
        var standing = await S3Fidelity.StoredPolicy(s3, bucket);
        var sids = (standing?["Statement"]?.AsArray() ?? []).Select(st => st?["Sid"]?.GetValue<string>()).ToList();
        Ensure(
            sids.SequenceEqual(["PublicRead"]),
            $"enabling BlockPublicPolicy must leave the existing policy in place; it reads {S3Fidelity.ReprJson(standing)}");

        await S3Fidelity.PollFor(
            () => S3Fidelity.Outcome(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy })),
            o => o != S3Fidelity.Ok,
            "a re-put of the public policy is refused once BlockPublicPolicy is on");
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = policy }),
            "the call succeeded where real AWS rejects it");
        Ensure(code == "AccessDenied", $"re-writing the public policy under BlockPublicPolicy must be AccessDenied; got {Py.Repr(code)}");
        Ensure(
            message == S3Fidelity.PublicPolicyRefusal(ctx, bucket),
            $"the BlockPublicPolicy refusal must name the caller, the action and the setting; got {Py.Repr(message)}");
        var after = await S3Fidelity.StoredPolicy(s3, bucket);
        Ensure(JsonNode.DeepEquals(after, standing), $"the refused re-put must leave the stored policy unchanged; got {S3Fidelity.ReprJson(after)}");
    }
}
