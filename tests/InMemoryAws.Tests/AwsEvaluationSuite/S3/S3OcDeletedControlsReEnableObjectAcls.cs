// Translated from behavioral/s3/check_s3_oc_deleted_controls_re_enable_object_acls.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-deleted-controls-re-enable-object-acls</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcDeletedControlsReEnableObjectAcls
{
    /// <summary>
    /// DeleteBucketOwnershipControls both 404s the next Get and re-enables object ACLs. PutObjectAcl,
    /// refused under the default BucketOwnerEnforced rule, succeeds once the rule is gone, and
    /// GetObjectAcl then reports the grant it stores.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-deleted-controls-re-enable-object-acls")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-nf-", _ => { });
        var rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(
            rules.SequenceEqual(["BucketOwnerEnforced"]),
            $"positive control: the fresh bucket must carry its default rule before the delete; got {Py.Repr(rules)}");

        const string key = "k";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "x" });
        var grant = $"uri=\"{S3Fidelity.LogDelivery}\"";
        var (beforeCode, beforeMessage) = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = key, GrantRead = grant }),
            "the call succeeded where real AWS rejects it");
        Ensure(
            beforeCode == "AccessControlListNotSupported",
            $"positive control: BucketOwnerEnforced must still refuse PutObjectAcl; got {Py.Repr(beforeCode)}");
        Ensure(
            beforeMessage == "The bucket does not allow ACLs",
            $"AccessControlListNotSupported must carry S3's own message; got {Py.Repr(beforeMessage)}");

        await s3.DeleteBucketOwnershipControlsAsync(new DeleteBucketOwnershipControlsRequest { BucketName = bucket });
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.GetBucketOwnershipControlsAsync(new GetBucketOwnershipControlsRequest { BucketName = bucket }),
            "the call succeeded where real AWS rejects it");
        Ensure(
            code == "OwnershipControlsNotFoundError",
            $"a bucket whose ownership controls were deleted must answer OwnershipControlsNotFoundError; got {Py.Repr(code)}");
        Ensure(
            message == NotFoundMessage,
            $"the not-found answer must carry the exact message {Py.Repr(NotFoundMessage)}; got {Py.Repr(message)}");

        await s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = key, GrantRead = grant });
        var acl = await S3Fidelity.ObjectAcl(s3, bucket, key);
        var afterGrants = S3Fidelity.LabelledGrants(acl.Owner, acl.Grants);
        Ensure(
            afterGrants.Contains(("group:LogDelivery", "READ")),
            $"with the controls deleted PutObjectAcl must be accepted and the grant stored; GetObjectAcl reports {Py.Repr(afterGrants)}");
    }

    /// <summary>The exact message real AWS returns with this refusal.</summary>
    private const string NotFoundMessage = "The bucket ownership controls were not found";
}
