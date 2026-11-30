// Translated from behavioral/s3/check_put_object_acl_grant_set_replaces_the_previous_acl_whole.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-acl-grant-set-replaces-the-previous-acl-whole</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectAclGrantSetReplacesThePreviousAclWhole
{
    private const string Check = "put-object-acl-grant-set-replaces-the-previous-acl-whole";
    private const string Key = "ledger/entry.txt";
    private const string Body = "acl replacement leaves these bytes alone\n";

    /// <summary>
    /// Each PutObjectAcl, by body or by grant header, replaces the object's whole ACL: no grant survives
    /// from the previous ACL, and the object's bytes and ETag stay as written.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-acl-grant-set-replaces-the-previous-acl-whole")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-aclswap-", Check, ObjectOwnership.BucketOwnerPreferred);
        var etag = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = Body })).ETag;

        var initial = await S3Fidelity.ObjectAcl(s3, bucket, Key);
        Ensure(
            Pairs(initial).SequenceEqual([("owner", "FULL_CONTROL")]),
            $"a new object's default ACL should be the owner's FULL_CONTROL alone; got {Py.Repr(Pairs(initial))}");
        var ownerId = initial.Owner.Id;
        await s3.PutObjectAclAsync(new PutObjectAclRequest
        {
            BucketName = bucket,
            Key = Key,
            AccessControlPolicy = new S3AccessControlList
            {
                Owner = new Owner { Id = ownerId },
                Grants = [S3Fidelity.UserGrant(ownerId, S3Permission.READ), S3Fidelity.UserGrant(ownerId, S3Permission.READ_ACP)],
            },
        });
        var afterBody = Pairs(await S3Fidelity.ObjectAcl(s3, bucket, Key));
        Ensure(
            afterBody.SequenceEqual([("owner", "READ"), ("owner", "READ_ACP")]),
            $"a body ACL of READ and READ_ACP should replace FULL_CONTROL entirely; got {Py.Repr(afterBody)}");

        await s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = Key, GrantWriteACP = $"id={ownerId}" });
        var afterHeader = Pairs(await S3Fidelity.ObjectAcl(s3, bucket, Key));
        Ensure(
            afterHeader.SequenceEqual([("owner", "WRITE_ACP")]),
            $"a lone x-amz-grant-write-acp header should leave only WRITE_ACP; got {Py.Repr(afterHeader)}");

        await s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = Key, ACL = S3CannedACL.Private });
        var afterCanned = Pairs(await S3Fidelity.ObjectAcl(s3, bucket, Key));
        Ensure(
            afterCanned.SequenceEqual([("owner", "FULL_CONTROL")]),
            $"the private canned ACL should restore the owner's FULL_CONTROL alone; got {Py.Repr(afterCanned)}");

        using var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key });
        var data = await S3Fidelity.ReadBody(got);
        Ensure(data.SequenceEqual(System.Text.Encoding.UTF8.GetBytes(Body)), $"three ACL replacements changed the object's bytes to {Py.Repr(data)}");
        Ensure(got.ETag == etag, $"the object's ETag moved from {Py.Repr(etag)} to {Py.Repr(got.ETag)} across ACL replacements");
    }

    /// <summary><c>_pairs(acl)</c>: sorted (grantee, permission) pairs, the object owner read as "owner".</summary>
    private static List<(string, string?)> Pairs(GetObjectAclResponse acl)
    {
        var ownerId = acl.Owner.Id;
        return [.. acl.Grants.Select(g =>
        {
            var who = S3Fidelity.GranteeType(g) == "CanonicalUser" && g.Grantee.CanonicalUser == ownerId
                ? "owner"
                : g.Grantee.URI ?? "another-canonical-user";
            return (who, g.Permission?.Value);
        }).Order()];
    }
}
