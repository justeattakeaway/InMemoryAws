// Translated from behavioral/s3/check_directory_bucket_put_bucket_acl_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-put-bucket-acl-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class DirectoryBucketPutBucketAclRejected
{
    private const string Check = "directory-bucket-put-bucket-acl-rejected";

    private const string ExpectedCode = "NotImplemented";

    private const string ExpectedMessage = "The information you provided implies functionality that is not implemented.";

    /// <summary>
    /// PutBucketAcl on a directory bucket is refused, since its ACLs stay disabled, while the same
    /// grant on a general purpose bucket that has ACLs enabled is stored and read back.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-put-bucket-acl-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var s3Ctl = ctx.S3Control;

        var gp = await S3Fidelity.NewBucket(ctx, "sim2real-gpacl-", ObjectOwnership.ObjectWriter);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = gp, TagSet = [new Tag { Key = "sim2real", Value = Check }] });

        var ownerId = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = gp })).Owner?.Id;
        Ensure(CanonicalId().IsMatch(ownerId ?? string.Empty), $"the bucket owner id is not a 64-hex canonical user id (length {(ownerId ?? string.Empty).Length})");
        var grant = $"id={ownerId}";

        await s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = gp, GrantFullControl = grant, GrantRead = grant });
        var stored = (await S3Fidelity.BucketGrants(s3, gp)).Select(g => (g.Grantee?.CanonicalUser, g.Permission?.Value)).ToHashSet();
        Ensure(
            stored.Contains((ownerId, "READ")),
            $"the general purpose bucket did not keep the READ grant; its grants are {Py.Repr(stored.Select(s => $"({s.CanonicalUser}, {s.Value})").Order(StringComparer.Ordinal).ToList())}");

        var directory = await DirectoryBucketLoggingCallsRejected.DirectoryBucket(ctx, "sim2real-dacl-", Check);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(s3Ctl, directory));
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = directory, Key = "probe.txt", ContentBody = "directory bucket payload" });

        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3Ctl.PutBucketAclAsync(new PutBucketAclRequest { BucketName = directory, GrantFullControl = grant, GrantRead = grant }),
            "the call was expected to be refused but returned a success");
        Ensure((code, message) == (ExpectedCode, ExpectedMessage), $"PutBucketAcl on a directory bucket answered {S3Fidelity.Repr((code, message))}");

        // Directory buckets offer no ACL reader (GetBucketAcl is unsupported on them), so the object
        // read through the session data plane is the consequence check after the refusal.
        var body = await S3Fidelity.GetBytes(s3, directory, "probe.txt");
        Ensure(body.SequenceEqual("directory bucket payload"u8.ToArray()), $"the directory bucket no longer serves its object after the refused ACL: {Py.Repr(body)}");
    }

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    internal static partial Regex CanonicalId();
}
