// Translated from behavioral/s3/check_s3_oc_enforced_accepts_owner_only_canned_acls_on_put_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-enforced-accepts-owner-only-canned-acls-on-put-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcEnforcedAcceptsOwnerOnlyCannedAclsOnPutObject
{
    /// <summary>
    /// Under BucketOwnerEnforced, PutObject still accepts the canned ACLs that grant only the owner.
    /// ACLs-disabled is not "every ACL header is refused": private, bucket-owner-full-control and
    /// bucket-owner-read are all accepted, and the stored object's ACL is the owner's FULL_CONTROL
    /// alone.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-enforced-accepts-owner-only-canned-acls-on-put-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-oc-canned-", "s3-oc-enforced-accepts-owner-only-canned-acls-on-put-object");
        string[] canned = ["private", "bucket-owner-full-control", "bucket-owner-read"];
        for (var i = 0; i < canned.Length; i++)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = $"obj-{i}", ContentBody = $"payload-{canned[i]}", CannedACL = new S3CannedACL(canned[i]) });
        }

        var keys = await S3Fidelity.SortedKeys(s3, bucket);
        Ensure(
            keys.SequenceEqual(Enumerable.Range(0, canned.Length).Select(i => $"obj-{i}")),
            $"all {canned.Length} writes must be stored; listing shows {Py.Repr(keys)}");
        for (var i = 0; i < canned.Length; i++)
        {
            var data = await S3Fidelity.GetBytes(s3, bucket, $"obj-{i}");
            Ensure(data.SequenceEqual(Encoding.UTF8.GetBytes($"payload-{canned[i]}")), $"obj-{i} (ACL={Py.Repr(canned[i])}) reads back {Py.Repr(data)}");
            var grants = await S3Fidelity.LabelledObjectGrants(s3, bucket, $"obj-{i}");
            Ensure(
                grants.SequenceEqual([("owner", "FULL_CONTROL")]),
                $"an object written with ACL={Py.Repr(canned[i])} into an ACL-disabled bucket must carry only the owner's FULL_CONTROL; got {Py.Repr(grants)}");
        }
    }
}
