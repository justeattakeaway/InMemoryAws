// Translated from behavioral/s3/check_s3_oc_enforced_put_object_acl_rejected_even_for_the_private_canned_acl.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-enforced-put-object-acl-rejected-even-for-the-private-canned-acl</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcEnforcedPutObjectAclRejectedEvenForThePrivateCannedAcl
{
    /// <summary>
    /// Under BucketOwnerEnforced, PutObjectAcl is refused for every owner-only canned ACL even though
    /// PutObject silently accepts the same header value, and the object's ACL stays owner-only
    /// throughout.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-enforced-put-object-acl-rejected-even-for-the-private-canned-acl")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-poacl-", _ => { });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "k", ContentBody = "x", CannedACL = S3CannedACL.Private });
        var baseline = await S3Fidelity.LabelledObjectGrants(s3, bucket, "k");
        Ensure(
            baseline.SequenceEqual([("owner", "FULL_CONTROL")]),
            $"PutObject ACL=private must be a no-op on an ACL-disabled bucket; got {Py.Repr(baseline)}");
        string[] canned = ["private", "bucket-owner-full-control", "bucket-owner-read"];
        var results = new Dictionary<string, (string? Code, string? Message)>(StringComparer.Ordinal);
        foreach (var acl in canned)
        {
            results[acl] = await S3Fidelity.ErrorPair(
                () => s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = "k", ACL = new S3CannedACL(acl) }),
                "the call succeeded; real AWS rejects it");
        }

        Ensure(
            results.Values.All(r => r == ("AccessControlListNotSupported", "The bucket does not allow ACLs")),
            "PutObjectAcl on an ACL-disabled bucket must be AccessControlListNotSupported with S3's own message for every " +
            $"owner-only canned ACL, while the same header values are accepted on PutObject; got {Py.Repr(results)}");
        var grants = await S3Fidelity.LabelledObjectGrants(s3, bucket, "k");
        Ensure(
            grants.SequenceEqual(baseline),
            $"the refused PutObjectAcl calls must leave the object ACL owner-only; {Py.Repr(baseline)} -> {Py.Repr(grants)}");
    }
}
