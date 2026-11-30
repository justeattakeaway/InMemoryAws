// Translated from behavioral/s3/check_put_object_acl_with_version_id_changes_only_that_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-acl-with-version-id-changes-only-that-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectAclWithVersionIdChangesOnlyThatVersion
{
    private const string Check = "put-object-acl-with-version-id-changes-only-that-version";
    private const string Key = "contracts/terms.txt";

    /// <summary>
    /// In a versioned bucket, PutObjectAcl with a VersionId rewrites that version's ACL alone; the current
    /// version keeps its ACL, and a versionless PutObjectAcl then touches only the current one.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-acl-with-version-id-changes-only-that-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-aclver-", Check, ObjectOwnership.BucketOwnerPreferred, versioned: true);

        var older = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "terms v1\n" })).VersionId;
        var newer = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "terms v2\n" })).VersionId;
        Ensure(older != newer, "two writes to one key in a versioned bucket returned the same VersionId");

        var ownerId = (await S3Fidelity.ObjectAcl(s3, bucket, Key)).Owner.Id;
        await s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = Key, VersionId = older, GrantRead = $"id={ownerId}" });
        var oldAcl = Held(await S3Fidelity.ObjectAcl(s3, bucket, Key, older));
        Ensure(oldAcl.SequenceEqual(["READ"]), $"the addressed older version should hold only READ; got {Py.Repr(oldAcl)}");
        var newAcl = Held(await S3Fidelity.ObjectAcl(s3, bucket, Key, newer));
        Ensure(newAcl.SequenceEqual(["FULL_CONTROL"]), $"the current version's ACL changed when only the older version was addressed: {Py.Repr(newAcl)}");
        var current = Held(await S3Fidelity.ObjectAcl(s3, bucket, Key));
        Ensure(current.SequenceEqual(["FULL_CONTROL"]), $"a versionless read should show the current version's ACL; got {Py.Repr(current)}");

        await s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = Key, GrantReadACP = $"id={ownerId}" });
        var newAfter = Held(await S3Fidelity.ObjectAcl(s3, bucket, Key, newer));
        Ensure(newAfter.SequenceEqual(["READ_ACP"]), $"a versionless PutObjectAcl should rewrite the current version; got {Py.Repr(newAfter)}");
        var oldAfter = Held(await S3Fidelity.ObjectAcl(s3, bucket, Key, older));
        Ensure(oldAfter.SequenceEqual(["READ"]), $"a versionless PutObjectAcl reached the older version too: {Py.Repr(oldAfter)}");

        using var response = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = older });
        var body = await S3Fidelity.ReadBody(response);
        Ensure(body.SequenceEqual("terms v1\n"u8.ToArray()), $"the older version's bytes changed to {Py.Repr(body)}");
    }

    /// <summary><c>_held(acl)</c>: sorted permissions, the object owner's bare and any other's prefixed.</summary>
    private static List<string> Held(GetObjectAclResponse acl) =>
        [.. acl.Grants.Select(g => g.Grantee?.CanonicalUser == acl.Owner.Id ? g.Permission?.Value ?? "None" : "other:" + g.Permission?.Value).Order(StringComparer.Ordinal)];
}
