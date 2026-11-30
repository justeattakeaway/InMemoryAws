// Translated from behavioral/s3/check_s3_oc_create_bucket_public_read_acl_rejected_under_default_ownership.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-create-bucket-public-read-acl-rejected-under-default-ownership</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcCreateBucketPublicReadAclRejectedUnderDefaultOwnership
{
    /// <summary>
    /// CreateBucket ACL=public-read with no ownership header is InvalidBucketAclWithObjectOwnership.
    /// Omitting the header defaults to BucketOwnerEnforced, which is what refuses the ACL, not Block
    /// Public Access; the control creates the same name with ACL=private and reads back that default.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-create-bucket-public-read-acl-rejected-under-default-ownership")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-oc-cbpub-");
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        var (code, message) = await S3Fidelity.ErrorPair(
            () => S3Fidelity.CreateNamedBucket(ctx, bucket, r => r.CannedACL = S3CannedACL.PublicRead),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            code == "InvalidBucketAclWithObjectOwnership",
            "a public-read ACL on CreateBucket under the default ownership must be " +
            $"InvalidBucketAclWithObjectOwnership; got {Py.Repr(code)}");
        Ensure(
            message == "Bucket cannot have ACLs set with ObjectOwnership's BucketOwnerEnforced setting",
            $"InvalidBucketAclWithObjectOwnership must carry S3's own message; got {Py.Repr(message)}");
        await S3Fidelity.CreateNamedBucket(ctx, bucket, r => r.CannedACL = S3CannedACL.Private);
        var rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(
            rules.SequenceEqual(["BucketOwnerEnforced"]),
            "positive control: ACL=private is owner-only and allowed; the bucket must default to " +
            $"BucketOwnerEnforced; got {Py.Repr(rules)}");
    }
}
