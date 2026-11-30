// Translated from behavioral/s3/check_object_acl_with_101_grants_rejected_and_100_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.object-acl-with-101-grants-rejected-and-100-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class ObjectAclWith101GrantsRejectedAnd100Kept
{
    private const string Check = "object-acl-with-101-grants-rejected-and-100-kept";
    private const string Key = "ledger/2024.csv";
    private const string Body = "id,amount\n1,10\n";
    private static readonly string[] Perms = ["READ", "READ_ACP", "WRITE_ACP", "FULL_CONTROL"];

    /// <summary>
    /// An object ACL holds at most 100 grants: 100 are stored, and 101 are refused, leaving the object's
    /// ACL and its bytes as they were.
    /// </summary>
    [Test]
    [DisplayName("s3.object-acl-with-101-grants-rejected-and-100-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-oacl-", Check, ObjectOwnership.BucketOwnerPreferred);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = Body });
        var owner = (await S3Fidelity.ObjectAcl(s3, bucket, Key)).Owner;

        var hundred = S3Fidelity.OwnerGrants(owner.Id, 100, Perms);
        await s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = Key, AccessControlPolicy = new S3AccessControlList { Owner = owner, Grants = hundred } });
        var written = S3Fidelity.GrantTriples(hundred);
        var kept = S3Fidelity.GrantTriples(await S3Fidelity.ObjectGrants(s3, bucket, Key));
        Ensure(kept.SequenceEqual(written), $"GetObjectAcl read {kept.Count} grants that differ from the 100 written");

        var codeMessage = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAclAsync(new PutObjectAclRequest
            {
                BucketName = bucket,
                Key = Key,
                AccessControlPolicy = new S3AccessControlList { Owner = owner, Grants = S3Fidelity.OwnerGrants(owner.Id, 101, Perms) },
            }),
            "PutObjectAcl accepted the ACL");
        Ensure(
            codeMessage == ("MalformedACLError", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"101 object grants were refused as {S3Fidelity.Repr(codeMessage)}");

        var now = S3Fidelity.GrantTriples(await S3Fidelity.ObjectGrants(s3, bucket, Key));
        Ensure(now.SequenceEqual(written), $"the refused ACL altered the object's grants: {now.Count} now, {written.Count} written");
        var body = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(body.SequenceEqual(System.Text.Encoding.UTF8.GetBytes(Body)), $"the object's bytes changed to {Py.Repr(body)}");
    }
}
