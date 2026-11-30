// Translated from behavioral/s3/check_put_bucket_acl_with_101_grants_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-acl-with-101-grants-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketAclWith101GrantsRejected
{
    private const string Check = "put-bucket-acl-with-101-grants-rejected";

    /// <summary>Grants one ACL may hold, per the ACL overview.</summary>
    private const int Ceiling = 100;

    /// <summary>Bucket permissions, rotated across the grants.</summary>
    private static readonly string[] BucketPerms = ["READ", "WRITE", "READ_ACP", "WRITE_ACP", "FULL_CONTROL"];

    private static readonly (string? Code, string? Message) Expected =
        ("MalformedACLError", "The XML you provided was not well-formed or did not validate against our published schema");

    /// <summary>
    /// A bucket ACL of exactly 100 grants is stored and read back whole, and a 101-grant one is refused
    /// without replacing the stored ACL.
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-acl-with-101-grants-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var name = await S3Fidelity.AclBucket(ctx, "sim2real-bacl-cap-", Check, ObjectOwnership.BucketOwnerPreferred);

        var owner = (await s3.GetBucketAclAsync(new GetBucketAclRequest { BucketName = name })).Owner.Id;
        var full = S3Fidelity.OwnerGrants(owner, Ceiling, BucketPerms);
        await s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = name, AccessControlPolicy = Acl(owner, full) });
        var held = await S3Fidelity.BucketGrants(s3, name);
        Ensure(held.Count == Ceiling, $"a {Ceiling}-grant bucket ACL read back {held.Count} grants");
        Ensure(
            S3Fidelity.SameCounts(S3Fidelity.CountByPermission(held), S3Fidelity.CountByPermission(full)),
            $"grants per permission read back as {Py.Repr(S3Fidelity.CountByPermission(held))}, sent " +
            $"{Py.Repr(S3Fidelity.CountByPermission(full))}");

        var got = await S3Fidelity.ErrorPair(
            () => s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = name, AccessControlPolicy = Acl(owner, S3Fidelity.OwnerGrants(owner, Ceiling + 1, BucketPerms)) }),
            "the oversized bucket ACL was accepted");
        Ensure(got == Expected, $"{Ceiling + 1} grants: expected {S3Fidelity.Repr(Expected)}, got {S3Fidelity.Repr(got)}");
        var later = await S3Fidelity.BucketGrants(s3, name);
        Ensure(
            S3Fidelity.SameCounts(S3Fidelity.CountByPermission(later), S3Fidelity.CountByPermission(held)),
            $"the refused ACL changed the bucket's grants to {Py.Repr(S3Fidelity.CountByPermission(later))}");
    }

    /// <summary><c>_acl(owner, n)</c>.</summary>
    private static S3AccessControlList Acl(string owner, List<S3Grant> grants) => new() { Owner = new Owner { Id = owner }, Grants = grants };
}
