// Translated from behavioral/s3/check_object_acl_set_on_one_version_leaves_sibling_versions_unchanged.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-acl-set-on-one-version-leaves-sibling-versions-unchanged</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectAclSetOnOneVersionLeavesSiblingVersionsUnchanged
{
    private const string Check = "object-acl-set-on-one-version-leaves-sibling-versions-unchanged";
    private const string Key = "ledger/entry.txt";

    /// <summary>
    /// An object ACL belongs to one version: a grant set on the older version leaves the current one
    /// unchanged, and a versionless PutObjectAcl changes only the current version.
    /// </summary>
    [Test]
    [DisplayName("s3.object-acl-set-on-one-version-leaves-sibling-versions-unchanged")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-veracl", Check, ObjectOwnership.BucketOwnerPreferred, versioned: true);

        var first = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "first entry" })).VersionId;
        var second = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "second entry" })).VersionId;
        Ensure(first != second, "two writes to a versioned bucket returned the same version id");

        var owner = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket })).Owner.Id;
        List<(string, string?)> ownerOnly = [("owner", "FULL_CONTROL")];
        Ensure((await Grants(s3, bucket, first)).SequenceEqual(ownerOnly), $"the first version starts with grants {Py.Repr(await Grants(s3, bucket, first))}");

        await s3.PutObjectAclAsync(new PutObjectAclRequest
        {
            BucketName = bucket,
            Key = Key,
            VersionId = first,
            GrantFullControl = $"id=\"{owner}\"",
            GrantReadACP = $"id=\"{owner}\"",
        });
        List<(string, string?)> widened = [("owner", "FULL_CONTROL"), ("owner", "READ_ACP")];
        Ensure(
            (await Grants(s3, bucket, first)).SequenceEqual(widened),
            $"the first version's grants after its own PutObjectAcl are {Py.Repr(await Grants(s3, bucket, first))}");
        Ensure(
            (await Grants(s3, bucket, second)).SequenceEqual(ownerOnly),
            $"a grant on the first version changed the second: {Py.Repr(await Grants(s3, bucket, second))}");
        Ensure(
            (await Grants(s3, bucket)).SequenceEqual(ownerOnly),
            $"a versionless read of the current version gives {Py.Repr(await Grants(s3, bucket))}");

        await s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = Key, GrantFullControl = $"id=\"{owner}\"", GrantRead = $"id=\"{owner}\"" });
        List<(string, string?)> current = [("owner", "FULL_CONTROL"), ("owner", "READ")];
        Ensure(
            (await Grants(s3, bucket, second)).SequenceEqual(current),
            $"a versionless PutObjectAcl left the current version with {Py.Repr(await Grants(s3, bucket, second))}");
        Ensure(
            (await Grants(s3, bucket, first)).SequenceEqual(widened),
            $"a versionless PutObjectAcl changed the older version to {Py.Repr(await Grants(s3, bucket, first))}");

        var bodies = new Dictionary<string, string>();
        foreach (var v in new[] { first, second })
        {
            using var response = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = v });
            bodies[v] = System.Text.Encoding.UTF8.GetString(await S3Fidelity.ReadBody(response));
        }

        Ensure(
            bodies[first] == "first entry" && bodies[second] == "second entry",
            $"ACL changes altered the version bodies: {Py.Repr(bodies.Values.Order(StringComparer.Ordinal).ToList())}");
    }

    /// <summary>
    /// <c>_grants(s3, bucket, version_id)</c>: the version's grants, the object owner's canonical id shown as
    /// <c>owner</c> and any other grantee by its type.
    /// </summary>
    private static async Task<List<(string, string?)>> Grants(IAmazonS3 s3, string bucket, string? versionId = null)
    {
        var acl = await S3Fidelity.ObjectAcl(s3, bucket, Key, versionId);
        var owner = acl.Owner.Id;
        return [.. acl.Grants.Select(g => (g.Grantee.CanonicalUser == owner ? "owner" : S3Fidelity.GranteeType(g) ?? "None", g.Permission?.Value)).Order()];
    }
}
