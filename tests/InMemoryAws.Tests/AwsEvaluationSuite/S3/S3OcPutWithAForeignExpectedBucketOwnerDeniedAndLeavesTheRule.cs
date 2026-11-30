// Translated from behavioral/s3/check_s3_oc_put_with_a_foreign_expected_bucket_owner_denied_and_leaves_the_rule.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-put-with-a-foreign-expected-bucket-owner-denied-and-leaves-the-rule</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcPutWithAForeignExpectedBucketOwnerDeniedAndLeavesTheRule
{
    /// <summary>
    /// PutBucketOwnershipControls with a foreign ExpectedBucketOwner is AccessDenied and leaves the
    /// existing rule untouched; the owner's own id still lands.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-put-with-a-foreign-expected-bucket-owner-denied-and-leaves-the-rule")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-ebop-", _ => { });
        var mine = ctx.Account;
        const string foreign = "111122223333";
        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutOwnership(s3, bucket, "ObjectWriter", foreign),
            "the call succeeded; real AWS rejects it, so there is no error");
        Ensure(
            error.Code == "AccessDenied",
            $"a put guarded by a foreign ExpectedBucketOwner must be AccessDenied; got {Py.Repr(error.Code)}");
        Ensure(
            error.Message == "Access Denied",
            $"the mismatch must carry the exact message 'Access Denied'; got {Py.Repr(error.Message)}");
        var rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(rules.SequenceEqual(["BucketOwnerEnforced"]), $"the denied put must not land; got {Py.Repr(rules)}");
        await S3Fidelity.PutOwnership(s3, bucket, "ObjectWriter", mine);
        rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(rules.SequenceEqual(["ObjectWriter"]), $"positive control: the owner's own id lands; got {Py.Repr(rules)}");
    }
}
