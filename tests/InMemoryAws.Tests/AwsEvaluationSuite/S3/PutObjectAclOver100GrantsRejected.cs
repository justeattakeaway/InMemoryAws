// Translated from behavioral/s3/check_put_object_acl_over_100_grants_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-acl-over-100-grants-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectAclOver100GrantsRejected
{
    private const string Check = "put-object-acl-over-100-grants-rejected";

    /// <summary>The documented ceiling on grants in one ACL.</summary>
    private const int MaxGrants = 100;

    /// <summary>Permissions an object ACL grant may carry; cycled so the grants are not all alike.</summary>
    private static readonly string[] Permissions = ["READ", "READ_ACP", "WRITE_ACP", "FULL_CONTROL"];

    private static readonly (string? Code, string? Message) Refusal =
        ("MalformedACLError", "The XML you provided was not well-formed or did not validate against our published schema");

    /// <summary>
    /// An object ACL holds at most 100 grants: exactly 100 are stored and read back, and a 101-grant
    /// PutObjectAcl is refused and leaves the stored 100 in place.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-acl-over-100-grants-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-acl-cap-", Check, ObjectOwnership.BucketOwnerPreferred);
        const string key = "grants/report.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "one hundred grants" });
        var ownerId = (await S3Fidelity.ObjectAcl(s3, bucket, key)).Owner.Id;

        // At the limit: all 100 grants are stored as sent.
        var atLimit = S3Fidelity.OwnerGrants(ownerId, MaxGrants, Permissions);
        await s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = key, AccessControlPolicy = Policy(ownerId, atLimit) });
        var stored = await S3Fidelity.ObjectGrants(s3, bucket, key);
        Ensure(stored.Count == MaxGrants, $"an ACL of {MaxGrants} grants read back with {stored.Count} grants");
        Ensure(
            S3Fidelity.SameCounts(S3Fidelity.CountByPermission(stored), S3Fidelity.CountByPermission(atLimit)),
            $"stored grants per permission {Py.Repr(S3Fidelity.CountByPermission(stored))} differ from the " +
            $"{Py.Repr(S3Fidelity.CountByPermission(atLimit))} sent");

        // One past the limit is refused.
        var got = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = key, AccessControlPolicy = Policy(ownerId, S3Fidelity.OwnerGrants(ownerId, MaxGrants + 1, Permissions)) }),
            "S3 accepted an ACL it should refuse");
        Ensure(got == Refusal, $"a {MaxGrants + 1}-grant ACL: expected {S3Fidelity.Repr(Refusal)}, got {S3Fidelity.Repr(got)}");

        // The refused write left the stored ACL untouched.
        var after = await S3Fidelity.ObjectGrants(s3, bucket, key);
        Ensure(
            S3Fidelity.SameCounts(S3Fidelity.CountByPermission(after), S3Fidelity.CountByPermission(stored)),
            $"after the refused write the ACL holds {Py.Repr(S3Fidelity.CountByPermission(after))}, expected {Py.Repr(S3Fidelity.CountByPermission(stored))}");
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.SequenceEqual("one hundred grants"u8.ToArray()), $"the object's body changed to {Py.Repr(body)}");
    }

    /// <summary><c>_policy(owner_id, count)</c>.</summary>
    private static S3AccessControlList Policy(string ownerId, List<S3Grant> grants) => new() { Owner = new Owner { Id = ownerId }, Grants = grants };
}
