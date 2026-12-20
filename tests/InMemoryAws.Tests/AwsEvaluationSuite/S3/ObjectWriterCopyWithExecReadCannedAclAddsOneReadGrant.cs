// Translated from behavioral/s3/check_object_writer_copy_with_exec_read_canned_acl_adds_one_read_grant.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Net;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-writer-copy-with-exec-read-canned-acl-adds-one-read-grant</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class ObjectWriterCopyWithExecReadCannedAclAddsOneReadGrant
{
    private const string Check = "object-writer-copy-with-exec-read-canned-acl-adds-one-read-grant";

    /// <summary>
    /// On an ObjectWriter bucket with Block Public Access on, a copy written with aws-exec-read
    /// carries the owner's FULL_CONTROL plus one READ grant, exactly as a PutObject with that canned
    /// ACL does, while a copy without x-amz-acl carries only the owner's grant.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/acl-overview.html#canned-acl
    /// </summary>
    [Test]
    [DisplayName("s3.object-writer-copy-with-exec-read-canned-acl-adds-one-read-grant")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-acl-ow-", Check, ObjectOwnership.ObjectWriter);
        var ownership = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(ownership.SequenceEqual(["ObjectWriter"]), $"the bucket's ownership rules are {Py.Repr(ownership)}, expected ObjectWriter only");
        var block = (await s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = bucket })).PublicAccessBlockConfiguration;
        Ensure(
            block.BlockPublicAcls == true && block.IgnorePublicAcls == true && block.BlockPublicPolicy == true && block.RestrictPublicBuckets == true,
            $"a new bucket's Block Public Access is {Py.Repr(new Dictionary<string, object?> { ["BlockPublicAcls"] = block.BlockPublicAcls, ["IgnorePublicAcls"] = block.IgnorePublicAcls, ["BlockPublicPolicy"] = block.BlockPublicPolicy, ["RestrictPublicBuckets"] = block.RestrictPublicBuckets })}, expected every setting on");

        var body = "exec-read source bytes"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "source.bin", InputStream = new MemoryStream(body) });
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "put-exec-read.bin", InputStream = new MemoryStream(body), CannedACL = S3CannedACL.AWSExecRead });
        Ensure(put.HttpStatusCode == HttpStatusCode.OK, $"PutObject with aws-exec-read answered {(int)put.HttpStatusCode}");
        var copied = await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = "source.bin",
            DestinationBucket = bucket,
            DestinationKey = "copy-exec-read.bin",
            CannedACL = S3CannedACL.AWSExecRead,
        });
        Ensure(copied.HttpStatusCode == HttpStatusCode.OK, $"CopyObject with aws-exec-read answered {(int)copied.HttpStatusCode}");
        var plain = await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = "source.bin", DestinationBucket = bucket, DestinationKey = "copy-plain.bin" });
        Ensure(plain.HttpStatusCode == HttpStatusCode.OK, $"CopyObject without an ACL answered {(int)plain.HttpStatusCode}");

        var (owner, putGrants) = await Grants(s3, bucket, "put-exec-read.bin");
        Ensure(CanonicalId().IsMatch(owner), $"the object owner id has shape {owner.Length} chars, not 64 hex");
        var ownerGrant = ("CanonicalUser", owner, "FULL_CONTROL");
        Ensure(
            putGrants.Count == 2 && putGrants.Contains(ownerGrant),
            $"PutObject with aws-exec-read must carry the owner FULL_CONTROL and one more grant; got {Shape(putGrants, owner)} as (type, permission, is-owner)");
        var extra = putGrants.First(g => g != ownerGrant);
        Ensure(extra.Type == "CanonicalUser" && extra.Permission == "READ", $"the grant aws-exec-read adds is {Py.Repr(extra.Type)}/{Py.Repr(extra.Permission)}, expected CanonicalUser/READ");

        // The READ grantee is an AWS-owned identity whose canonical id the documentation does not
        // publish, so it is graded by shape and by equality between the PutObject and the copy.
        var grantee = extra.Id ?? string.Empty;
        Ensure(
            grantee != owner && CanonicalId().IsMatch(grantee),
            $"the READ grantee must be a 64-hex canonical user other than the owner; got an id of {grantee.Length} chars, 64-hex={Py.Repr(CanonicalId().IsMatch(grantee))}, same as owner={Py.Repr(grantee == owner)}");
        var (copyOwner, copyGrants) = await Grants(s3, bucket, "copy-exec-read.bin");
        Ensure(
            copyOwner == owner,
            $"the copy's owner must equal the PutObject control's owner; copy owner id has {copyOwner.Length} chars, 64-hex={Py.Repr(CanonicalId().IsMatch(copyOwner))}, same=False");
        Ensure(
            copyGrants.SequenceEqual(putGrants),
            $"the copy written with aws-exec-read carries a grant list different from the PutObject control: {Shape(copyGrants, owner)} as (type, permission, is-owner)");
        var (plainOwner, plainGrants) = await Grants(s3, bucket, "copy-plain.bin");
        Ensure(
            plainOwner == owner && plainGrants.SequenceEqual([ownerGrant]),
            $"a copy written without x-amz-acl must carry only the owner FULL_CONTROL grant; got {Shape(plainGrants, owner)} as (type, permission, is-owner)");
        var got = await S3Fidelity.GetBytes(s3, bucket, "copy-exec-read.bin");
        Ensure(got.AsSpan().SequenceEqual(body), $"the copy serves {Py.Repr(got)}, expected the source bytes {Py.Repr(body)}");
    }

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex CanonicalId();

    /// <summary><c>_grants</c>: (owner id, sorted (type, id-or-uri, permission) triples) of the object's ACL.</summary>
    private static async Task<(string Owner, List<(string? Type, string? Id, string? Permission)> Rows)> Grants(IAmazonS3 s3, string bucket, string key)
    {
        var acl = await S3Fidelity.ObjectAcl(s3, bucket, key);
        List<(string? Type, string? Id, string? Permission)> rows =
        [
            .. (acl.Grants ?? [])
                .Select(g => (S3Fidelity.GranteeType(g), g.Grantee?.CanonicalUser ?? g.Grantee?.URI, g.Permission?.Value))
                .OrderBy(r => r.Item1, StringComparer.Ordinal)
                .ThenBy(r => r.Item2, StringComparer.Ordinal)
                .ThenBy(r => r.Item3, StringComparer.Ordinal),
        ];
        return (acl.Owner?.Id ?? string.Empty, rows);
    }

    /// <summary><c>[(t, p, i == owner) for t, i, p in grants]</c>, as Python prints it.</summary>
    private static string Shape(IEnumerable<(string? Type, string? Id, string? Permission)> grants, string owner) =>
        "[" + string.Join(", ", grants.Select(g => $"({Py.Repr(g.Type)}, {Py.Repr(g.Permission)}, {Py.Repr(g.Id == owner)})")) + "]";
}
