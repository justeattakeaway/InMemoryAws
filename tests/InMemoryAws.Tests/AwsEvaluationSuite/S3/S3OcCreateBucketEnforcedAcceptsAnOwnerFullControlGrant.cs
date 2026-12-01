// Translated from behavioral/s3/check_s3_oc_create_bucket_enforced_accepts_an_owner_full_control_grant.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-create-bucket-enforced-accepts-an-owner-full-control-grant</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcCreateBucketEnforcedAcceptsAnOwnerFullControlGrant
{
    /// <summary>
    /// CreateBucket with BucketOwnerEnforced accepts ACL=private and a FULL_CONTROL grant naming the
    /// owner's own canonical id, and both buckets read back as BucketOwnerEnforced with only the owner's
    /// FULL_CONTROL grant.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-create-bucket-enforced-accepts-an-owner-full-control-grant")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var ownerId = (await s3.ListBucketsAsync(new ListBucketsRequest { MaxBuckets = 1 })).Owner.Id;
        var byGrant = await S3Fidelity.NewBucket(ctx, "sim2real-oc-ofc-", r =>
        {
            r.ObjectOwnership = ObjectOwnership.BucketOwnerEnforced;
            r.Grants = [S3Fidelity.UserGrant(ownerId, S3Permission.FULL_CONTROL)];
        });
        var byCanned = await S3Fidelity.NewBucket(ctx, "sim2real-oc-priv-", r =>
        {
            r.ObjectOwnership = ObjectOwnership.BucketOwnerEnforced;
            r.CannedACL = S3CannedACL.Private;
        });
        foreach (var bucket in new[] { byGrant, byCanned })
        {
            var rules = await S3Fidelity.OwnershipRules(s3, bucket);
            Ensure(rules.SequenceEqual(["BucketOwnerEnforced"]), $"{Py.Repr(bucket)} must be BucketOwnerEnforced; got {Py.Repr(rules)}");
            var grants = await S3Fidelity.LabelledBucketGrants(s3, bucket);
            Ensure(
                grants.SequenceEqual([("owner", "FULL_CONTROL")]),
                $"{Py.Repr(bucket)} must carry the owner's FULL_CONTROL alone; got {Py.Repr(grants)}");
        }
    }
}
