// Translated from behavioral/s3/check_put_object_acl_policy_without_owner_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-acl-policy-without-owner-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectAclPolicyWithoutOwnerRejected
{
    private const string Check = "put-object-acl-policy-without-owner-rejected";
    private const string Key = "inbox/note.json";
    private const string Payload = "{\"status\": \"draft\"}";

    private static readonly (string? Code, string? Message) Malformed =
        ("MalformedACLError", "The XML you provided was not well-formed or did not validate against our published schema");

    /// <summary>
    /// An AccessControlPolicy body with grants but no Owner element is refused as malformed and leaves the
    /// object's ACL and bytes as they were; the same body with its Owner is applied.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-acl-policy-without-owner-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-aclowner-", Check, ObjectOwnership.BucketOwnerPreferred);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = Payload });

        var start = await S3Fidelity.ObjectAcl(s3, bucket, Key);
        Ensure(Grants(start).SequenceEqual([(true, "FULL_CONTROL")]), $"a new object should hold the owner's FULL_CONTROL only; got {Py.Repr(Grants(start))}");
        var ownerId = start.Owner.Id;
        List<S3Grant> grants() => [S3Fidelity.UserGrant(ownerId, S3Permission.READ_ACP)];

        var got = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = Key, AccessControlPolicy = new S3AccessControlList { Grants = grants() } }),
            "PutObjectAcl without an Owner was accepted");
        Ensure(got == Malformed, $"an ACL body with no Owner should be refused as {S3Fidelity.Repr(Malformed)}; got {S3Fidelity.Repr(got)}");
        var unchanged = Grants(await S3Fidelity.ObjectAcl(s3, bucket, Key));
        Ensure(unchanged.SequenceEqual([(true, "FULL_CONTROL")]), $"the refused ACL body still altered the object's grants: {Py.Repr(unchanged)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(body.SequenceEqual(System.Text.Encoding.UTF8.GetBytes(Payload)), $"the refused ACL body changed the object's bytes to {Py.Repr(body)}");

        await s3.PutObjectAclAsync(new PutObjectAclRequest
        {
            BucketName = bucket,
            Key = Key,
            AccessControlPolicy = new S3AccessControlList { Owner = new Owner { Id = ownerId }, Grants = grants() },
        });
        var applied = Grants(await S3Fidelity.ObjectAcl(s3, bucket, Key));
        Ensure(applied.SequenceEqual([(true, "READ_ACP")]), $"the body with its Owner should leave only READ_ACP; got {Py.Repr(applied)}");
    }

    /// <summary><c>_grants(acl)</c>: sorted (is-owner, permission) pairs.</summary>
    private static List<(bool, string?)> Grants(GetObjectAclResponse acl) =>
        [.. acl.Grants.Select(g => (g.Grantee?.CanonicalUser == acl.Owner.Id, g.Permission?.Value)).Order()];
}
