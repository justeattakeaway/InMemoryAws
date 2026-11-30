// Translated from behavioral/s3/check_s3_pab_ignore_public_acls_denies_anonymous_list_of_a_public_read_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-ignore-public-acls-denies-anonymous-list-of-a-public-read-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabIgnorePublicAclsDeniesAnonymousListOfAPublicReadBucket
{
    /// <summary>
    /// IgnorePublicAcls denies an anonymous ListObjectsV2 on a public-read bucket ACL. The bucket-ACL
    /// grant (ListBucket) and the object-ACL grant (GetObject) are separate authorization decisions;
    /// clearing the block must then expose the one key written.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-ignore-public-acls-denies-anonymous-list-of-a-public-read-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-scn-pab-anonlist-", "s3-pab-ignore-public-acls-denies-anonymous-list-of-a-public-read-bucket", ObjectOwnership.ObjectWriter);
        await S3Fidelity.PutPab(s3, bucket, ignoreAcls: true, policy: true, restrict: true);

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "exports/part-0001.csv", ContentBody = "a,b\n1,2\n" });
        await s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, ACL = S3CannedACL.PublicRead });

        var (code, message) = await S3Fidelity.ErrorPair(
            () => S3Fidelity.AnonymousProbe(ctx).ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket }),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            code == "AccessDenied",
            $"with IgnorePublicAcls True an unsigned ListObjectsV2 on a public-read bucket must be AccessDenied; got {Py.Repr(code)}");
        Ensure(message == "Access Denied", $"unexpected AccessDenied message; got {Py.Repr(message)}");

        await S3Fidelity.PutPab(s3, bucket, acls: false, ignoreAcls: false, policy: true, restrict: true);
        await S3Fidelity.PollFor(
            () => S3Fidelity.Outcome(() => S3Fidelity.AnonymousProbe(ctx).ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })),
            o => o == S3Fidelity.Ok,
            "an unsigned list succeeds once IgnorePublicAcls is cleared");
        var listing = await S3Fidelity.AnonymousProbe(ctx).ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket });
        var keys = (listing.S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(
            keys.SequenceEqual(["exports/part-0001.csv"]),
            $"once the bucket ACL is honoured the unsigned list must return exactly the one key; got {Py.Repr(keys)}");
    }
}
