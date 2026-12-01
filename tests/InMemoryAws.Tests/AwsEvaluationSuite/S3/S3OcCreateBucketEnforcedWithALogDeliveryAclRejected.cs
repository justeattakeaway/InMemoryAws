// Translated from behavioral/s3/check_s3_oc_create_bucket_enforced_with_a_log_delivery_acl_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-create-bucket-enforced-with-a-log-delivery-acl-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcCreateBucketEnforcedWithALogDeliveryAclRejected
{
    /// <summary>
    /// CreateBucket ObjectOwnership=BucketOwnerEnforced with a LogDelivery ACL, canned or by grant header,
    /// is refused. Both ACL spellings, x-amz-acl and x-amz-grant-*, must hit the same refusal, and the
    /// control shows the identical ACL is legal once the header says ObjectWriter.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-create-bucket-enforced-with-a-log-delivery-acl-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-oc-cbld-");
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        var codes = new Dictionary<string, string?>
        {
            ["canned"] = (await S3Fidelity.Error(
                () => S3Fidelity.CreateNamedBucket(ctx, bucket, r =>
                {
                    r.ObjectOwnership = ObjectOwnership.BucketOwnerEnforced;
                    r.CannedACL = S3CannedACL.LogDeliveryWrite;
                }),
                "the call succeeded; real AWS rejects it, so there is no error code")).Code,
            ["grant"] = (await S3Fidelity.Error(
                () => S3Fidelity.CreateNamedBucket(ctx, bucket, r =>
                {
                    r.ObjectOwnership = ObjectOwnership.BucketOwnerEnforced;
                    r.Grants = [S3Fidelity.GroupGrant(S3Fidelity.LogDelivery, S3Permission.WRITE)];
                }),
                "the call succeeded; real AWS rejects it, so there is no error code")).Code,
        };
        Ensure(
            codes["canned"] == "InvalidBucketAclWithObjectOwnership" && codes["grant"] == "InvalidBucketAclWithObjectOwnership",
            "a LogDelivery ACL beside BucketOwnerEnforced must be InvalidBucketAclWithObjectOwnership in " +
            $"both spellings; got {Py.Repr(codes)}");
        await S3Fidelity.CreateNamedBucket(ctx, bucket, r =>
        {
            r.ObjectOwnership = ObjectOwnership.ObjectWriter;
            r.CannedACL = S3CannedACL.LogDeliveryWrite;
        });
        var grants = await S3Fidelity.LabelledBucketGrants(s3, bucket);
        Ensure(
            grants.Contains(("group:LogDelivery", "WRITE")),
            $"positive control: under ObjectWriter the same canned ACL is stored; got {Py.Repr(grants)}");
    }
}
