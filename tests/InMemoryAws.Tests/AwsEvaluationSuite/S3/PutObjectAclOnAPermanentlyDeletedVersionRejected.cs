// Translated from behavioral/s3/check_put_object_acl_on_a_permanently_deleted_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-acl-on-a-permanently-deleted-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectAclOnAPermanentlyDeletedVersionRejected
{
    private const string Check = "put-object-acl-on-a-permanently-deleted-version-rejected";
    private const string Key = "reports/summary.csv";

    /// <summary>
    /// PutObjectAcl naming a version that was permanently deleted is refused as a missing version, while
    /// the same grant on the surviving version of the key is applied.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-acl-on-a-permanently-deleted-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-goneacl", Check, ObjectOwnership.BucketOwnerPreferred, versioned: true);

        var kept = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "region,total\nwest,7\n" })).VersionId;
        var gone = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = "region,total\nwest,9\n" })).VersionId;
        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Key, VersionId = gone });

        var listed = (await S3Fidelity.Versions(s3, bucket, Key)).Select(v => v.VersionId).ToList();
        Ensure(listed.SequenceEqual([kept]), $"after the versioned delete the key lists {listed.Count} version(s)");

        var owner = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = bucket })).Owner.Id;
        PutObjectAclRequest Grant(string versionId) => new()
        {
            BucketName = bucket,
            Key = Key,
            VersionId = versionId,
            GrantFullControl = $"id=\"{owner}\"",
            GrantReadACP = $"id=\"{owner}\"",
        };

        var got = await S3Fidelity.ErrorPair(() => s3.PutObjectAclAsync(Grant(gone)), "the request was expected to be refused but succeeded");
        Ensure(
            got == ("NoSuchVersion", "The specified version does not exist."),
            $"PutObjectAcl on a permanently deleted version answered {S3Fidelity.Repr(got)}");
        Ensure(
            (await Permissions(s3, bucket, kept)).SequenceEqual(["FULL_CONTROL"]),
            $"the refused call changed the surviving version's grants to {Py.Repr(await Permissions(s3, bucket, kept))}");

        await s3.PutObjectAclAsync(Grant(kept));
        Ensure(
            (await Permissions(s3, bucket, kept)).SequenceEqual(["FULL_CONTROL", "READ_ACP"]),
            $"the same grant on the surviving version left {Py.Repr(await Permissions(s3, bucket, kept))}");
    }

    /// <summary><c>_permissions(s3, bucket, version_id)</c>: the version's permissions, sorted.</summary>
    private static async Task<List<string?>> Permissions(IAmazonS3 s3, string bucket, string versionId) =>
        [.. (await S3Fidelity.ObjectAcl(s3, bucket, Key, versionId)).Grants.Select(g => g.Permission?.Value).Order(StringComparer.Ordinal)];
}
