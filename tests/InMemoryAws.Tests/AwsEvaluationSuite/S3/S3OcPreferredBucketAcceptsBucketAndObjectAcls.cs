// Translated from behavioral/s3/check_s3_oc_preferred_bucket_accepts_bucket_and_object_acls.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-preferred-bucket-accepts-bucket-and-object-acls</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcPreferredBucketAcceptsBucketAndObjectAcls
{
    /// <summary>
    /// Under BucketOwnerPreferred ACLs stay enabled: a LogDelivery bucket ACL and object grant are
    /// both stored. Preferred and Enforced both name the bucket owner, but only Enforced disables
    /// ACLs; collapsing the two refuses these writes.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-preferred-bucket-accepts-bucket-and-object-acls")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-pref-", r => r.ObjectOwnership = ObjectOwnership.BucketOwnerPreferred);
        await s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, ACL = S3CannedACL.LogDeliveryWrite });
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "k",
            ContentBody = "x",
            Grants = [S3Fidelity.GroupGrant(S3Fidelity.LogDelivery, S3Permission.READ)],
        });
        var bucketGrants = await S3Fidelity.LabelledBucketGrants(s3, bucket);
        List<(string, string?)> want = [("group:LogDelivery", "READ_ACP"), ("group:LogDelivery", "WRITE"), ("owner", "FULL_CONTROL")];
        Ensure(
            bucketGrants.SequenceEqual(want),
            $"under BucketOwnerPreferred the bucket ACL must be stored as {Py.Repr(want)}; got {Py.Repr(bucketGrants)}");
        var objectGrants = await S3Fidelity.LabelledObjectGrants(s3, bucket, "k");
        Ensure(
            objectGrants.SequenceEqual([("group:LogDelivery", "READ")]),
            $"under BucketOwnerPreferred the object grant must be stored; got {Py.Repr(objectGrants)}");
    }
}
