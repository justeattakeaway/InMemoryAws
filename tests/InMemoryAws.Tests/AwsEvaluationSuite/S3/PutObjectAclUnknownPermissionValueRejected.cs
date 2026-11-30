// Translated from behavioral/s3/check_put_object_acl_unknown_permission_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-acl-unknown-permission-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectAclUnknownPermissionValueRejected
{
    private const string Check = "put-object-acl-unknown-permission-value-rejected";
    private const string Key = "reports/q3.csv";

    private static readonly (string? Code, string? Message) Malformed =
        ("MalformedACLError", "The XML you provided was not well-formed or did not validate against our published schema");

    /// <summary>
    /// An object ACL whose grant names a permission outside the five S3 defines is refused as malformed
    /// and the object keeps its ACL; the same grant naming READ is applied.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-acl-unknown-permission-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-aclperm-", Check, ObjectOwnership.BucketOwnerPreferred);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "region,total\nwest,7\n" });

        var before = await S3Fidelity.ObjectAcl(s3, bucket, Key);
        Ensure(Permissions(before).SequenceEqual(["FULL_CONTROL"]), $"a new object should carry only the owner's FULL_CONTROL; got {Py.Repr(Permissions(before))}");
        var me = before.Owner.Id;
        S3AccessControlList Policy(string permission) => new()
        {
            Owner = new Owner { Id = me },
            Grants = [S3Fidelity.UserGrant(me, new S3Permission(permission))],
        };

        var got = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = Key, AccessControlPolicy = Policy("READ_WRITE") }),
            "expected the ACL to be refused, but PutObjectAcl succeeded");
        Ensure(got == Malformed, $"a grant of permission READ_WRITE should be refused as {S3Fidelity.Repr(Malformed)}; got {S3Fidelity.Repr(got)}");
        var kept = Permissions(await S3Fidelity.ObjectAcl(s3, bucket, Key));
        Ensure(kept.SequenceEqual(["FULL_CONTROL"]), $"the refused ACL still changed the object's grants to {Py.Repr(kept)}");

        await s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = Key, AccessControlPolicy = Policy("READ") });
        var applied = Permissions(await S3Fidelity.ObjectAcl(s3, bucket, Key));
        Ensure(applied.SequenceEqual(["READ"]), $"the same ACL naming READ should leave only READ; got {Py.Repr(applied)}");
    }

    /// <summary><c>_permissions(acl)</c>: the sorted permissions the object owner holds; any other grantee quoted by type.</summary>
    private static List<string> Permissions(GetObjectAclResponse acl) =>
        [.. acl.Grants.Select(g => g.Grantee?.CanonicalUser == acl.Owner.Id ? g.Permission?.Value ?? "None" : $"{S3Fidelity.GranteeType(g)}:{g.Permission?.Value}").Order(StringComparer.Ordinal)];
}
