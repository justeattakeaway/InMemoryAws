// Translated from behavioral/s3/check_s3_oc_enforcing_hides_object_acl_grants_and_reverting_restores_them.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-enforcing-hides-object-acl-grants-and-reverting-restores-them</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcEnforcingHidesObjectAclGrantsAndRevertingRestoresThem
{
    /// <summary>
    /// BucketOwnerEnforced masks a stored object grant; reverting to ObjectWriter reveals it again.
    /// Disabling ACLs stops evaluating stored ACLs rather than rewriting them.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-enforcing-hides-object-acl-grants-and-reverting-restores-them")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-mask-", r => r.ObjectOwnership = ObjectOwnership.ObjectWriter);
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "k",
            ContentBody = "x",
            Grants = [S3Fidelity.GroupGrant(S3Fidelity.LogDelivery, S3Permission.READ)],
        });
        var before = await S3Fidelity.LabelledObjectGrants(s3, bucket, "k");
        Ensure(before.SequenceEqual([("group:LogDelivery", "READ")]), $"seeded grant must be stored; got {Py.Repr(before)}");
        await S3Fidelity.PutOwnership(s3, bucket, "BucketOwnerEnforced");
        Ensure((await S3Fidelity.OwnershipRules(s3, bucket)).SequenceEqual(["BucketOwnerEnforced"]), "the switch to BucketOwnerEnforced must land");
        var masked = await S3Fidelity.LabelledObjectGrants(s3, bucket, "k");
        Ensure(
            masked.SequenceEqual([("owner", "FULL_CONTROL")]),
            $"with ACLs disabled the object must report the owner's FULL_CONTROL only; got {Py.Repr(masked)}");
        await S3Fidelity.PutOwnership(s3, bucket, "ObjectWriter");
        var after = await S3Fidelity.LabelledObjectGrants(s3, bucket, "k");
        Ensure(
            after.SequenceEqual(before),
            $"re-enabling ACLs must reveal the stored grant unchanged {Py.Repr(before)}; got {Py.Repr(after)}");
    }
}
