// Translated from behavioral/s3/check_s3_pab_ignore_public_acls_hides_the_stored_allusers_grant_from_acl_reads.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-ignore-public-acls-hides-the-stored-allusers-grant-from-acl-reads</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabIgnorePublicAclsHidesTheStoredAllusersGrantFromAclReads
{
    /// <summary>
    /// Under IgnorePublicAcls, GetObjectAcl and GetBucketAcl omit a stored AllUsers READ grant;
    /// clearing IgnorePublicAcls shows the grant on both again without a rewrite.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-ignore-public-acls-hides-the-stored-allusers-grant-from-acl-reads")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // ObjectWriter: under the BucketOwnerEnforced default, ACLs are disabled outright.
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-aclview-", r => r.ObjectOwnership = ObjectOwnership.ObjectWriter);
        await S3Fidelity.PutPab(s3, bucket, ignoreAcls: true, policy: true, restrict: true);

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "report.csv", ContentBody = "id,total\n1,10\n", CannedACL = S3CannedACL.PublicRead });
        await s3.PutBucketAclAsync(new PutBucketAclRequest { BucketName = bucket, ACL = S3CannedACL.PublicRead });

        var hiddenObj = S3Fidelity.AllUsersPermissions(await S3Fidelity.ObjectGrants(s3, bucket, "report.csv"));
        var hiddenBkt = S3Fidelity.AllUsersPermissions(await S3Fidelity.BucketGrants(s3, bucket));
        Ensure(
            hiddenObj.Count == 0 && hiddenBkt.Count == 0,
            $"while IgnorePublicAcls is True, neither ACL read may report the AllUsers grant; GetObjectAcl reported {Py.Repr(hiddenObj)} and GetBucketAcl {Py.Repr(hiddenBkt)}");

        await S3Fidelity.PutPab(s3, bucket, acls: false, ignoreAcls: false, policy: true, restrict: true);
        var shown = await S3Fidelity.PollFor(
            async () => (
                S3Fidelity.AllUsersPermissions(await S3Fidelity.ObjectGrants(s3, bucket, "report.csv")),
                S3Fidelity.AllUsersPermissions(await S3Fidelity.BucketGrants(s3, bucket))),
            v => v.Item1.Count > 0 && v.Item2.Count > 0,
            "the AllUsers grant reappears once IgnorePublicAcls is cleared");
        Ensure(
            shown.Item1.SequenceEqual(["READ"]) && shown.Item2.SequenceEqual(["READ"]),
            "the grant was stored all along, so clearing IgnorePublicAcls must surface exactly AllUsers READ on both the object " +
            $"and the bucket ACL; got {Py.Repr(shown)}");
    }
}
