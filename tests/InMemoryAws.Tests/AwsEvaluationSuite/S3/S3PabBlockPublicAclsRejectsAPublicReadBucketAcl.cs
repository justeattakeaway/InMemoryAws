// Translated from behavioral/s3/check_s3_pab_block_public_acls_rejects_a_public_read_bucket_acl.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-block-public-acls-rejects-a-public-read-bucket-acl</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabBlockPublicAclsRejectsAPublicReadBucketAcl
{
    /// <summary>
    /// With BlockPublicAcls set, PutBucketAcl public-read is AccessDenied and the grant never lands;
    /// clearing exactly BlockPublicAcls (BlockPublicPolicy and RestrictPublicBuckets stay set) is what
    /// makes the identical call, and the stored grant, land.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-block-public-acls-rejects-a-public-read-bucket-acl")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-bktacl-", r => r.ObjectOwnership = ObjectOwnership.ObjectWriter);

        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, ACL = S3CannedACL.PublicRead }),
            "the call succeeded; real AWS rejects it");
        Ensure(code == "AccessDenied", $"PutBucketAcl public-read under the full block must be AccessDenied; got {Py.Repr(code)}");
        var expectedMessage = S3Fidelity.PublicAclRefusal(ctx, "PutBucketAcl", $"arn:aws:s3:::{bucket}");
        Ensure(message == expectedMessage, $"expected message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");

        // Relax the block so nothing would MASK a stored grant: BlockPublicAcls and IgnorePublicAcls off.
        await S3Fidelity.PutPab(s3, bucket, acls: false, ignoreAcls: false, policy: true, restrict: true);
        var leaked = S3Fidelity.AllUsersPermissions(await S3Fidelity.BucketGrants(s3, bucket));
        Ensure(
            leaked.Count == 0,
            $"the refused put must not have stored anything: with nothing masking it the bucket ACL must still grant AllUsers nothing; got {Py.Repr(leaked)}");

        // Positive control, and the differential barrier for the absence above: the same put is now
        // accepted and the same read reports the grant it stored.
        await S3Fidelity.PollFor(
            () => S3Fidelity.Outcome(() => s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, ACL = S3CannedACL.PublicRead })),
            o => o == S3Fidelity.Ok,
            "PutBucketAcl public-read is accepted once BlockPublicAcls is cleared");
        var granted = S3Fidelity.AllUsersPermissions(await S3Fidelity.BucketGrants(s3, bucket));
        Ensure(granted.SequenceEqual(["READ"]), $"the accepted public-read ACL must read back as AllUsers READ; got {Py.Repr(granted)}");
    }
}
