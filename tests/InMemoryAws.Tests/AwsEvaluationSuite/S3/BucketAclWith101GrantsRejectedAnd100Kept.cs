// Translated from behavioral/s3/check_bucket_acl_with_101_grants_rejected_and_100_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-acl-with-101-grants-rejected-and-100-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketAclWith101GrantsRejectedAnd100Kept
{
    private const string Check = "bucket-acl-with-101-grants-rejected-and-100-kept";
    private static readonly string[] Permissions = ["READ", "WRITE", "READ_ACP", "WRITE_ACP", "FULL_CONTROL"];

    /// <summary>
    /// A bucket ACL holds at most 100 grants: 100 are stored, 101 are refused and the stored ACL is left
    /// exactly as it was.
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-acl-with-101-grants-rejected-and-100-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-aclmax-", Check, ObjectOwnership.BucketOwnerPreferred);

        var owner = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket })).Owner;
        var atLimit = S3Fidelity.OwnerGrants(owner.Id, 100, Permissions);
        await s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, AccessControlPolicy = new S3AccessControlList { Owner = owner, Grants = atLimit } });
        var sent = S3Fidelity.GrantTriples(atLimit);
        var stored = S3Fidelity.GrantTriples(await S3Fidelity.BucketGrants(s3, bucket));
        Ensure(stored.SequenceEqual(sent), $"an ACL of 100 grants read back as {stored.Count} grants that differ from the ones sent");

        var over = S3Fidelity.OwnerGrants(owner.Id, 101, Permissions);
        var got = await S3Fidelity.ErrorPair(
            () => s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, AccessControlPolicy = new S3AccessControlList { Owner = owner, Grants = over } }),
            "the call was accepted");
        (string?, string?) expected = ("MalformedACLError", "The XML you provided was not well-formed or did not validate against our published schema");
        Ensure(got == expected, $"an ACL of 101 grants was answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(expected)}");

        var after = S3Fidelity.GrantTriples(await S3Fidelity.BucketGrants(s3, bucket));
        Ensure(after.SequenceEqual(sent), $"the refused ACL changed the stored one: {after.Count} grants now, {sent.Count} sent");
    }
}
