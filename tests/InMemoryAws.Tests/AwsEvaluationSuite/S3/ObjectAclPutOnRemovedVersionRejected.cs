// Translated from behavioral/s3/check_object_acl_put_on_removed_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-acl-put-on-removed-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectAclPutOnRemovedVersionRejected
{
    private const string Check = "object-acl-put-on-removed-version-rejected";
    private const string Key = "ledger/entry.csv";
    private static readonly (string? Code, string? Message) Gone = ("NoSuchVersion", "The specified version does not exist.");

    /// <summary>
    /// PutObjectAcl naming a version id that was permanently deleted is refused with NoSuchVersion,
    /// changes no surviving version's ACL, and the same grant on a live version id is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.object-acl-put-on-removed-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-acl-gone-", Check, ObjectOwnership.BucketOwnerPreferred, versioned: true);

        var kept = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "row,1" })).VersionId;
        var removed = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "row,2" })).VersionId;
        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Key, VersionId = removed });

        var listed = (await S3Fidelity.Versions(s3, bucket, Key)).Select(v => v.VersionId).ToHashSet();
        Ensure(listed.SetEquals([kept]), $"after deleting one of two versions the key lists {listed.Count} version(s)");

        var owner = (await S3Fidelity.ObjectAcl(s3, bucket, Key, kept)).Owner.Id;
        PutObjectAclRequest Grants(string versionId) => new()
        {
            BucketName = bucket,
            Key = Key,
            VersionId = versionId,
            GrantFullControl = $"id=\"{owner}\"",
            GrantReadACP = $"id=\"{owner}\"",
        };

        var got = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAclAsync(Grants(removed)),
            "the call was expected to be refused but succeeded");
        Ensure(got == Gone, $"PutObjectAcl on a deleted version id answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Gone)}");

        var read = await S3Fidelity.ErrorPair(
            () => S3Fidelity.ObjectAcl(s3, bucket, Key, removed),
            "the call was expected to be refused but succeeded");
        Ensure(read == Gone, $"GetObjectAcl on the deleted version id answered {S3Fidelity.Repr(read)}, expected {S3Fidelity.Repr(Gone)}");
        var survivor = S3Fidelity.GrantPairs((await S3Fidelity.ObjectAcl(s3, bucket, Key, kept)).Grants);
        Ensure(
            survivor.SetEquals([(owner, "FULL_CONTROL")]),
            $"the refused PutObjectAcl left the surviving version with grants {S3Fidelity.ReprSet(survivor)}");

        await s3.PutObjectAclAsync(Grants(kept));
        var applied = S3Fidelity.GrantPairs((await S3Fidelity.ObjectAcl(s3, bucket, Key, kept)).Grants);
        HashSet<(string?, string?)> want = [(owner, "FULL_CONTROL"), (owner, "READ_ACP")];
        Ensure(applied.SetEquals(want), $"the same grant on the live version id stored {S3Fidelity.ReprSet(applied)}, expected {S3Fidelity.ReprSet(want)}");
    }
}
