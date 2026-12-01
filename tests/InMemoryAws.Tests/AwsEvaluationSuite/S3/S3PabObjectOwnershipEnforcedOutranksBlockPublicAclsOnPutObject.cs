// Translated from behavioral/s3/check_s3_pab_object_ownership_enforced_outranks_block_public_acls_on_put_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-object-ownership-enforced-outranks-block-public-acls-on-put-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabObjectOwnershipEnforcedOutranksBlockPublicAclsOnPutObject
{
    /// <summary>
    /// On a default bucket, PutObject and CreateMultipartUpload with a public-read ACL are both
    /// AccessControlListNotSupported, not AccessDenied: BucketOwnerEnforced ownership disables ACLs
    /// before Block Public Access is even consulted. The positive control (no ACL) succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-object-ownership-enforced-outranks-block-public-acls-on-put-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-order-", _ => { });

        var got = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "a.txt", ContentBody = "x", CannedACL = S3CannedACL.PublicRead }),
            "the call succeeded; real AWS rejects it");
        Ensure(
            got == ("AccessControlListNotSupported", AclsDisabledMessage),
            "a public-read PutObject on a BucketOwnerEnforced bucket must be refused for the ownership reason first " +
            $"(AccessControlListNotSupported, {Py.Repr(AclsDisabledMessage)}); got {S3Fidelity.Repr(got)}");
        var head = (await S3Fidelity.HeadError(s3, bucket, "a.txt", "the call succeeded; real AWS rejects it, so there is no error code")).Code;
        Ensure(head == "404", $"the refused PutObject must have stored nothing; HeadObject gave {Py.Repr(head)}");

        var mpu = await S3Fidelity.ErrorPair(
            () => s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = "mpu.txt", CannedACL = S3CannedACL.PublicRead }),
            "the call succeeded; real AWS rejects it");
        Ensure(
            mpu == ("AccessControlListNotSupported", AclsDisabledMessage),
            "a public-read CreateMultipartUpload on the same bucket must be refused the identical way " +
            $"(AccessControlListNotSupported, {Py.Repr(AclsDisabledMessage)}); got {S3Fidelity.Repr(mpu)}");
        var open = await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, "mpu.txt");
        Ensure(open.Count == 0, $"the refused CreateMultipartUpload must open nothing; listed {Py.Repr(open)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "a.txt", ContentBody = "x" });
        var body = await S3Fidelity.GetBytes(s3, bucket, "a.txt");
        Ensure(body.SequenceEqual("x"u8.ToArray()), $"the positive control (no ACL) must store and read back the object; got {Py.Repr(body)}");
    }

    private const string AclsDisabledMessage = "The bucket does not allow ACLs";
}
