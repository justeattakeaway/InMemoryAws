// Translated from behavioral/s3/check_bucket_owner_preferred_restores_per_version_acls_after_enforcement.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-owner-preferred-restores-per-version-acls-after-enforcement</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketOwnerPreferredRestoresPerVersionAclsAfterEnforcement
{
    private const string Key = "report.csv";

    /// <summary>
    /// Moving from BucketOwnerEnforced back to BucketOwnerPreferred restores each object version's stored
    /// ACL, while a version written during enforcement keeps only the owner's full control.
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-owner-preferred-restores-per-version-acls-after-enforcement")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-ocver-", "ownership-acl-restore", ObjectOwnership.BucketOwnerPreferred, versioned: true);
        var ownerId = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket })).Owner.Id;

        var first = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            ContentBody = "first",
            Grants = [S3Fidelity.GroupGrant(S3Fidelity.LogDelivery, S3Permission.READ)],
        });
        var v1 = first.VersionId;
        var stored = Summary(await S3Fidelity.ObjectAcl(s3, bucket, Key, v1), ownerId);
        Ensure(
            stored.SequenceEqual([("group:LogDelivery", "READ")]),
            $"the first version must store exactly the explicit LogDelivery READ grant; got {Py.Repr(stored)}");

        await SetOwnership(s3, bucket, "BucketOwnerEnforced");
        var masked = Summary(await S3Fidelity.ObjectAcl(s3, bucket, Key, v1), ownerId);
        Ensure(
            masked.SequenceEqual([("owner", "FULL_CONTROL")]),
            $"with ACLs disabled the first version must report only the owner's FULL_CONTROL; got {Py.Repr(masked)}");

        var v2 = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "second" })).VersionId;
        Ensure(v2 != v1, "the write during enforcement must create a new version");

        await SetOwnership(s3, bucket, "BucketOwnerPreferred");
        var restored = Summary(await S3Fidelity.ObjectAcl(s3, bucket, Key, v1), ownerId);
        Ensure(restored.SequenceEqual(stored), $"re-enabling ACLs must restore the first version's grant {Py.Repr(stored)}; got {Py.Repr(restored)}");
        var later = await S3Fidelity.ObjectAcl(s3, bucket, Key, v2);
        Ensure(later.Owner.Id == ownerId, "the version written during enforcement must be owned by the bucket owner");
        var laterGrants = Summary(later, ownerId);
        Ensure(
            laterGrants.SequenceEqual([("owner", "FULL_CONTROL")]),
            $"the version written during enforcement must keep only the owner's FULL_CONTROL; got {Py.Repr(laterGrants)}");

        using var current = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key });
        var body = await S3Fidelity.ReadBody(current);
        Ensure(
            current.VersionId == v2 && body.SequenceEqual("second"u8.ToArray()),
            $"the current version must be the later write; got version shape len={current.VersionId?.Length}");
    }

    /// <summary><c>_summary(acl, owner_id)</c>: sorted (grantee, permission) pairs, the bucket owner as 'owner' and groups by name.</summary>
    private static List<(string, string?)> Summary(GetObjectAclResponse acl, string ownerId) =>
        [.. acl.Grants.Select(g => (S3Fidelity.GranteeType(g) switch
        {
            "CanonicalUser" => g.Grantee.CanonicalUser == ownerId ? "owner" : "other-canonical-user",
            "Group" => "group:" + (g.Grantee.URI ?? string.Empty).Split('/')[^1],
            var other => other ?? "None",
        }, g.Permission?.Value)).Order()];

    /// <summary><c>_set_ownership(s3, bucket, value)</c>: puts the rule and checks it reads back.</summary>
    private static async Task SetOwnership(IAmazonS3 s3, string bucket, string value)
    {
        await S3Fidelity.PutOwnership(s3, bucket, value);
        var got = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(got.SequenceEqual([value]), $"ownership controls read back as {Py.Repr(got)}");
    }
}
