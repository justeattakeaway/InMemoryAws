// Translated from behavioral/s3/check_owner_enforced_put_object_acl_rejected_even_for_an_owner_only_body.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.owner-enforced-put-object-acl-rejected-even-for-an-owner-only-body</summary>
[Category("AwsEvaluationSuite")]
public sealed class OwnerEnforcedPutObjectAclRejectedEvenForAnOwnerOnlyBody
{
    private const string Check = "owner-enforced-put-object-acl-rejected-even-for-an-owner-only-body";
    private static readonly (string? Code, string? Message) NoAcls = ("AccessControlListNotSupported", "The bucket does not allow ACLs");

    /// <summary>
    /// Under BucketOwnerEnforced an upload with ACL bucket-owner-full-control is stored, but PutObjectAcl
    /// is AccessControlListNotSupported even for a body granting only the owner FULL_CONTROL, and leaves
    /// the stored grants; once ObjectWriter is back the identical body is applied.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/about-object-ownership.html
    /// </summary>
    [Test]
    [DisplayName("s3.owner-enforced-put-object-acl-rejected-even-for-an-owner-only-body")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-ocx-", Check, ObjectOwnership.ObjectWriter);
        const string key = "ledger.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream("ownership controls under test"u8.ToArray()) });
        var owner = (await S3Fidelity.ObjectAcl(s3, bucket, key)).Owner.Id;
        Ensure(Regex.IsMatch(owner, "^[0-9a-f]{64}$"), "the object owner's canonical id is not 64 hex characters");
        await s3.PutObjectAclAsync(new PutObjectAclRequest
        {
            BucketName = bucket,
            Key = key,
            AccessControlPolicy = new S3AccessControlList
            {
                Owner = new Owner { Id = owner },
                Grants = [S3Fidelity.UserGrant(owner, S3Permission.FULL_CONTROL), S3Fidelity.GroupGrant(S3Fidelity.LogDelivery, S3Permission.READ)],
            },
        });
        HashSet<(string?, string?)> withLog = [(owner, "FULL_CONTROL"), (S3Fidelity.LogDelivery, "READ")];
        Ensure((await Grants(s3, bucket, key)).SetEquals(withLog), "the ObjectWriter bucket did not store the LogDelivery READ grant");

        await SetOwnership(s3, bucket, "BucketOwnerEnforced");
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "canned.txt",
            InputStream = new MemoryStream("canned owner ACL"u8.ToArray()),
            CannedACL = S3CannedACL.BucketOwnerFullControl,
        });
        var canned = await Grants(s3, bucket, "canned.txt");
        Ensure(canned.SetEquals([(owner, "FULL_CONTROL")]), $"the canned bucket-owner-full-control upload reads grants {S3Fidelity.ReprSet(canned)}");
        PutObjectAclRequest OwnerOnly() => new()
        {
            BucketName = bucket,
            Key = key,
            AccessControlPolicy = new S3AccessControlList
            {
                Owner = new Owner { Id = owner },
                Grants = [S3Fidelity.UserGrant(owner, S3Permission.FULL_CONTROL)],
            },
        };
        var got = await S3Fidelity.ErrorPair(() => s3.PutObjectAclAsync(OwnerOnly()), "the call was expected to be refused but returned");
        Ensure(got == NoAcls, $"an owner-only PutObjectAcl under BucketOwnerEnforced gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(NoAcls)}");
        var enforcedView = await Grants(s3, bucket, key);
        Ensure(
            enforcedView.SetEquals([(owner, "FULL_CONTROL")]),
            $"under BucketOwnerEnforced the object ACL reads {S3Fidelity.ReprSet(enforcedView)}; only the owner may show");

        await SetOwnership(s3, bucket, "ObjectWriter");
        var kept = await Grants(s3, bucket, key);
        Ensure(kept.SetEquals(withLog), $"after the refused call and re-enabling ACLs the grants read {S3Fidelity.ReprSet(kept)}, expected {S3Fidelity.ReprSet(withLog)}");
        await s3.PutObjectAclAsync(OwnerOnly());
        var applied = await Grants(s3, bucket, key);
        Ensure(applied.SetEquals([(owner, "FULL_CONTROL")]), $"the identical owner-only body applied grants {S3Fidelity.ReprSet(applied)}");
    }

    /// <summary><c>_set_ownership</c>: puts the ownership rule and reads it back.</summary>
    private static async Task SetOwnership(IAmazonS3 s3, string bucket, string value)
    {
        await S3Fidelity.PutOwnership(s3, bucket, value);
        var rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(rules.SequenceEqual([value]), $"GetBucketOwnershipControls after putting {value} read {Py.Repr(rules)}");
    }

    /// <summary><c>_grants</c>: the object's grants as a set of (id-or-uri, permission).</summary>
    private static async Task<HashSet<(string?, string?)>> Grants(IAmazonS3 s3, string bucket, string key) =>
        [.. ((await S3Fidelity.ObjectAcl(s3, bucket, key)).Grants ?? []).Select(g => (g.Grantee?.CanonicalUser ?? g.Grantee?.URI, g.Permission?.Value))];
}
