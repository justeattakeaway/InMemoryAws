// Translated from behavioral/s3/check_s3_oc_enforced_put_bucket_acl_rejected_even_for_the_private_canned_acl.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-enforced-put-bucket-acl-rejected-even-for-the-private-canned-acl</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcEnforcedPutBucketAclRejectedEvenForThePrivateCannedAcl
{
    /// <summary>
    /// Under BucketOwnerEnforced, PutBucketAcl ACL=private is refused. The identical call succeeds
    /// after switching the ownership controls to ObjectWriter.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-enforced-put-bucket-acl-rejected-even-for-the-private-canned-acl")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-pbacl-", _ => { });
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, ACL = S3CannedACL.Private }),
            "the call succeeded where real AWS rejects it");
        Ensure(
            code == "AccessControlListNotSupported",
            $"PutBucketAcl ACL=private on an ACL-disabled bucket must be AccessControlListNotSupported; got {Py.Repr(code)}");
        Ensure(
            message == "The bucket does not allow ACLs",
            $"AccessControlListNotSupported must carry S3's own message; got {Py.Repr(message)}");
        await S3Fidelity.PutOwnership(s3, bucket, "ObjectWriter");
        await s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, ACL = S3CannedACL.Private });
        var grants = await S3Fidelity.LabelledBucketGrants(s3, bucket);
        Ensure(
            grants.SequenceEqual([("owner", "FULL_CONTROL")]),
            $"positive control: once ObjectWriter, the same PutBucketAcl must be stored as the owner's FULL_CONTROL; got {Py.Repr(grants)}");
    }
}
