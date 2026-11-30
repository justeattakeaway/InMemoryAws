// Translated from behavioral/s3/check_object_acl_on_noncurrent_version_leaves_current_version_alone.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-acl-on-noncurrent-version-leaves-current-version-alone</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectAclOnNoncurrentVersionLeavesCurrentVersionAlone
{
    private const string Check = "object-acl-on-noncurrent-version-leaves-current-version-alone";
    private const string Key = "reports/summary.txt";

    /// <summary>
    /// An object ACL is held per version: PutObjectAcl with a versionId changes only that version, while
    /// the current version, and a versionless ACL read, keep the ACL they were written with.
    /// </summary>
    [Test]
    [DisplayName("s3.object-acl-on-noncurrent-version-leaves-current-version-alone")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-acl-ver-", Check, ObjectOwnership.BucketOwnerPreferred, versioned: true);

        var first = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "first draft" })).VersionId;
        var second = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "second draft" })).VersionId;
        Ensure(first != second, $"two writes to a versioned key returned one version id ({Py.Repr(first)} twice)");

        var owner = (await S3Fidelity.ObjectAcl(s3, bucket, Key, first)).Owner.Id;
        HashSet<(string?, string?)> full = [(owner, "FULL_CONTROL")];
        foreach (var vid in new[] { first, second })
        {
            var initial = S3Fidelity.GrantPairs((await S3Fidelity.ObjectAcl(s3, bucket, Key, vid)).Grants);
            Ensure(initial.SetEquals(full), $"a freshly written version holds grants {S3Fidelity.ReprSet(initial)}, expected {S3Fidelity.ReprSet(full)}");
        }

        await s3.PutObjectAclAsync(new PutObjectAclRequest
        {
            BucketName = bucket,
            Key = Key,
            VersionId = first,
            GrantFullControl = $"id=\"{owner}\"",
            GrantReadACP = $"id=\"{owner}\"",
        });
        HashSet<(string?, string?)> widened = [.. full, (owner, "READ_ACP")];

        var old = S3Fidelity.GrantPairs((await S3Fidelity.ObjectAcl(s3, bucket, Key, first)).Grants);
        Ensure(old.SetEquals(widened), $"the version the ACL was put on holds {S3Fidelity.ReprSet(old)}, expected {S3Fidelity.ReprSet(widened)}");

        var current = S3Fidelity.GrantPairs((await S3Fidelity.ObjectAcl(s3, bucket, Key, second)).Grants);
        Ensure(current.SetEquals(full), $"the current version's ACL changed to {S3Fidelity.ReprSet(current)} after a PutObjectAcl on another version");
        var versionless = S3Fidelity.GrantPairs((await S3Fidelity.ObjectAcl(s3, bucket, Key)).Grants);
        Ensure(versionless.SetEquals(full), $"a versionless ACL read gave {S3Fidelity.ReprSet(versionless)}, expected {S3Fidelity.ReprSet(full)}");

        // A versionless PutObjectAcl targets the current version only; the older one keeps its grants.
        await s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = Key, ACL = S3CannedACL.Private });
        var afterPrivate = S3Fidelity.GrantPairs((await S3Fidelity.ObjectAcl(s3, bucket, Key, first)).Grants);
        Ensure(afterPrivate.SetEquals(widened), $"a versionless PutObjectAcl rewrote the older version's grants to {S3Fidelity.ReprSet(afterPrivate)}");

        using var response = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = first });
        var body = await S3Fidelity.ReadBody(response);
        Ensure(body.SequenceEqual("first draft"u8.ToArray()), $"the older version's content read back as {Py.Repr(body)}");
    }
}
