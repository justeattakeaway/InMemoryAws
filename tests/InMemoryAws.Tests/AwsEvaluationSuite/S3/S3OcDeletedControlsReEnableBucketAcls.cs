// Translated from behavioral/s3/check_s3_oc_deleted_controls_re_enable_bucket_acls.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-deleted-controls-re-enable-bucket-acls</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcDeletedControlsReEnableBucketAcls
{
    /// <summary>
    /// Deleting ownership controls re-enables ACLs: a refused log-delivery ACL is then stored. The
    /// delete's effect is observed on PutBucketAcl/GetBucketAcl against the earlier refusal.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-deleted-controls-re-enable-bucket-acls")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-reacl-", _ => { });
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, ACL = S3CannedACL.LogDeliveryWrite }),
            "the call succeeded; real AWS rejects it");
        Ensure(
            code == "AccessControlListNotSupported",
            "under the default BucketOwnerEnforced a log-delivery-write bucket ACL must be refused with " +
            $"AccessControlListNotSupported; got {Py.Repr(code)}");
        Ensure(
            message == "The bucket does not allow ACLs",
            $"AccessControlListNotSupported must carry S3's own message; got {Py.Repr(message)}");
        await s3.DeleteBucketOwnershipControlsAsync(new DeleteBucketOwnershipControlsRequest { BucketName = bucket });
        await s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, ACL = S3CannedACL.LogDeliveryWrite });
        var grants = await S3Fidelity.LabelledBucketGrants(s3, bucket);
        List<(string, string?)> want = [("group:LogDelivery", "READ_ACP"), ("group:LogDelivery", "WRITE"), ("owner", "FULL_CONTROL")];
        Ensure(
            grants.SequenceEqual(want),
            $"with the controls deleted the canned log-delivery-write ACL must be stored as {Py.Repr(want)}; " +
            $"GetBucketAcl reports {Py.Repr(grants)}");
    }
}
