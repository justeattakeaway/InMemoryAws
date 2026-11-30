// Translated from behavioral/s3/check_public_acl_on_an_owner_enforced_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.public-acl-on-an-owner-enforced-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PublicAclOnAnOwnerEnforcedBucketRejected
{
    private const string AclsDisabledMessage = "The bucket does not allow ACLs";

    /// <summary>
    /// BucketOwnerEnforced disables ACLs on every route, not just PutObject: the refusal is
    /// AccessControlListNotSupported, nothing is written, and the identical call with no ACL succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.public-acl-on-an-owner-enforced-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-scn-subdir-", _ => { });

        // BlockPublicAcls off, the other three protections on -- so a rejection below cannot be credited
        // to Block Public Access; the bucket's default BucketOwnerEnforced ownership is the only guard left.
        await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest
        {
            BucketName = bucket,
            PublicAccessBlockConfiguration = S3Fidelity.Block(acls: false, ignoreAcls: true, policy: true, restrict: true),
        });
        var rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(
            rules.SequenceEqual(["BucketOwnerEnforced"]),
            $"a bucket created without OwnershipControls defaults to BucketOwnerEnforced; got {Py.Repr(rules)}");

        const string src = "source.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = src, ContentBody = "source-bytes" });
        const string copyKey = "copied/public.txt";
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.CopyObjectAsync(new CopyObjectRequest
            {
                SourceBucket = bucket,
                SourceKey = src,
                DestinationBucket = bucket,
                DestinationKey = copyKey,
                CannedACL = S3CannedACL.PublicRead,
            }),
            "the call succeeded where AWS refuses it");
        Ensure(
            code == "AccessControlListNotSupported",
            $"CopyObject ACL=public-read on an owner-enforced bucket raised {Py.Repr(code)}, expected " +
            "AccessControlListNotSupported");
        Ensure(message == AclsDisabledMessage, $"unexpected CopyObject message {Py.Repr(message)}");
        Ensure((await S3CoreFidelity.ListAllKeys(s3, bucket, copyKey)).Count == 0, "the rejected CopyObject must not have written the object");
        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = src, DestinationBucket = bucket, DestinationKey = copyKey });
        Ensure(
            (await S3CoreFidelity.ListAllKeys(s3, bucket, copyKey)).SequenceEqual([copyKey]),
            "positive control: the same CopyObject without an ACL must succeed");

        const string mpuKey = "uploaded/public.bin";
        (code, message) = await S3Fidelity.ErrorPair(
            () => s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = mpuKey, CannedACL = S3CannedACL.PublicRead }),
            "the call succeeded where AWS refuses it");
        Ensure(
            code == "AccessControlListNotSupported",
            $"CreateMultipartUpload ACL=public-read on an owner-enforced bucket raised {Py.Repr(code)}, " +
            "expected AccessControlListNotSupported");
        Ensure(message == AclsDisabledMessage, $"unexpected CreateMultipartUpload message {Py.Repr(message)}");
        Ensure((await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, mpuKey)).Count == 0, "the rejected CreateMultipartUpload must not have opened an upload");
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = mpuKey })).UploadId;
        Ensure(
            (await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, mpuKey)).SequenceEqual([uploadId]),
            "positive control: the same CreateMultipartUpload without an ACL must open one upload");
        await s3.AbortMultipartUploadAsync(bucket, mpuKey, uploadId);
    }
}
