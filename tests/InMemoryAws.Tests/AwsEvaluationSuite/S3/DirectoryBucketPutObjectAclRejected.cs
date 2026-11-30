// Translated from behavioral/s3/check_directory_bucket_put_object_acl_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-put-object-acl-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketPutObjectAclRejected
{
    private const string Check = "directory-bucket-put-object-acl-rejected";

    /// <summary>
    /// PutObjectAcl on a directory bucket object is refused and the object stays readable, while
    /// the same grant on an object in a general purpose bucket with ACLs enabled is stored.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-put-object-acl-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var s3Ctl = ctx.S3Control;

        var gp = await S3Fidelity.NewBucket(ctx, "sim2real-gpoacl-", ObjectOwnership.ObjectWriter);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = gp, TagSet = [new Tag { Key = "sim2real", Value = Check }] });

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = gp, Key = "notes/a.txt", ContentBody = "general purpose payload" });
        var ownerId = (await s3.GetObjectAclAsync(new GetObjectAclRequest { BucketName = gp, Key = "notes/a.txt" })).Owner?.Id;
        Ensure(
            DirectoryBucketPutBucketAclRejected.CanonicalId().IsMatch(ownerId ?? string.Empty),
            $"the object owner id is not a 64-hex canonical user id (length {(ownerId ?? string.Empty).Length})");
        var grant = $"id={ownerId}";
        await s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = gp, Key = "notes/a.txt", GrantFullControl = grant, GrantRead = grant });
        var stored = (await S3Fidelity.ObjectGrants(s3, gp, "notes/a.txt")).Select(g => (g.Grantee?.CanonicalUser, g.Permission?.Value)).ToHashSet();
        Ensure(
            stored.Contains((ownerId, "READ")),
            $"the general purpose object did not keep the READ grant; its grants are {Py.Repr(stored.Select(s => $"({s.CanonicalUser}, {s.Value})").Order(StringComparer.Ordinal).ToList())}");

        var directory = await DirectoryBucketLoggingCallsRejected.DirectoryBucket(ctx, "sim2real-doacl-", Check);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(s3Ctl, directory));
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = directory, Key = "notes/a.txt", ContentBody = "directory bucket payload" });

        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = directory, Key = "notes/a.txt", GrantFullControl = grant, GrantRead = grant }),
            "the call was expected to be refused but returned a success");
        Ensure((code, message) == ("NotSupported", "This bucket does not support ACLs"), $"PutObjectAcl on a directory bucket object answered {S3Fidelity.Repr((code, message))}");

        var body = await S3Fidelity.GetBytes(s3, directory, "notes/a.txt");
        Ensure(body.SequenceEqual("directory bucket payload"u8.ToArray()), $"the directory bucket object reads back as {Py.Repr(body)} after the refused ACL");
    }
}
