// Translated from behavioral/s3/check_s3_oc_switch_to_enforced_rejected_while_the_bucket_acl_grants_log_delivery.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-switch-to-enforced-rejected-while-the-bucket-acl-grants-log-delivery</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcSwitchToEnforcedRejectedWhileTheBucketAclGrantsLogDelivery
{
    /// <summary>
    /// PutBucketOwnershipControls BucketOwnerEnforced is InvalidBucketAclWithObjectOwnership while the
    /// bucket ACL grants LogDelivery; the rule stays ObjectWriter, and once the ACL is reset to
    /// private the same switch lands.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-switch-to-enforced-rejected-while-the-bucket-acl-grants-log-delivery")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-sw-", r =>
        {
            r.ObjectOwnership = ObjectOwnership.ObjectWriter;
            r.CannedACL = S3CannedACL.LogDeliveryWrite;
        });
        var (code, message) = await S3Fidelity.ErrorPair(() => S3Fidelity.PutOwnership(s3, bucket, "BucketOwnerEnforced"), "the call succeeded where real AWS rejects it");
        Ensure(
            code == "InvalidBucketAclWithObjectOwnership",
            $"disabling ACLs while the bucket ACL grants LogDelivery must be InvalidBucketAclWithObjectOwnership; got {Py.Repr(code)}");
        Ensure(
            message == "Bucket cannot have ACLs set with ObjectOwnership's BucketOwnerEnforced setting",
            $"InvalidBucketAclWithObjectOwnership must carry S3's own message; got {Py.Repr(message)}");
        var rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(rules.SequenceEqual(["ObjectWriter"]), $"the refused switch must leave ObjectWriter; got {Py.Repr(rules)}");
        await s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, ACL = S3CannedACL.Private });
        await S3Fidelity.PutOwnership(s3, bucket, "BucketOwnerEnforced");
        rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(
            rules.SequenceEqual(["BucketOwnerEnforced"]),
            $"positive control: with the ACL reset to private the same switch must land; got {Py.Repr(rules)}");
    }
}
