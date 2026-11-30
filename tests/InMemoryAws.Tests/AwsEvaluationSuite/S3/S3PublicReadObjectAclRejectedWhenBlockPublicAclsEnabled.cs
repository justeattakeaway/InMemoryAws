// Translated from behavioral/s3/check_s3_public_read_object_acl_rejected_when_block_public_acls_enabled.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-public-read-object-acl-rejected-when-block-public-acls-enabled</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PublicReadObjectAclRejectedWhenBlockPublicAclsEnabled
{
    /// <summary>
    /// BlockPublicAcls rejects a public-read PutObjectAcl with AccessDenied and grants nothing, while
    /// a non-public canned ACL succeeds; with the block lifted the same call succeeds, and
    /// IgnorePublicAcls still denies an anonymous GET.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-public-read-object-acl-rejected-when-block-public-acls-enabled")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-scn-aclblock-");
        // Under the BucketOwnerEnforced default every PutObjectAcl fails with
        // AccessControlListNotSupported, which would pass the negative for the wrong reason.
        await S3Fidelity.CreateNamedBucket(ctx, bucket, r => r.ObjectOwnership = ObjectOwnership.ObjectWriter);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        // Full setup: ACLs are enabled on this bucket, and only the public ones are blocked.
        await S3Fidelity.PutPab(s3, bucket, acls: true, ignoreAcls: true, policy: true, restrict: true);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "deals.csv", ContentBody = "deal_id\nD1\n" });
        var baseline = await S3Fidelity.ObjectAcl(s3, bucket, "deals.csv");
        Ensure(
            !string.IsNullOrEmpty(baseline.Owner?.Id),
            $"the ACL machinery must be live on this bucket for the negative below to mean anything; GetObjectAcl returned {S3Fidelity.Describe(baseline.Grants)}");

        // --- break exactly one thing: ask for a PUBLIC canned ACL.
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = "deals.csv", ACL = S3CannedACL.PublicRead }),
            "the call succeeded; real AWS rejects it");
        Ensure(code == "AccessDenied", $"BlockPublicAcls=True must reject a public-read object ACL with AccessDenied, got {Py.Repr(code)}");
        // The message names the caller's own identity, read here rather than pinned.
        var expected = S3Fidelity.PublicAclRefusal(ctx, "PutObjectAcl", $"arn:aws:s3:::{bucket}/deals.csv");
        Ensure(message == expected, $"expected the message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // --- the effect is absent: no AllUsers grant reached the object.
        var after = await S3Fidelity.ObjectAcl(s3, bucket, "deals.csv");
        var grantees = (after.Grants ?? []).Select(g => g.Grantee?.URI).ToList();
        Ensure(!grantees.Contains(S3Fidelity.AllUsers), $"the rejected call still granted public access: grants are {S3Fidelity.Describe(after.Grants)}");
        Ensure(grantees.All(u => u is null), $"no group grantee should exist on the object at all, got URIs {Py.Repr(grantees)}");

        // --- the positive control: the SAME API with a non-public canned ACL succeeds.
        await s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = "deals.csv", ACL = S3CannedACL.BucketOwnerFullControl });
        var control = await S3Fidelity.ObjectAcl(s3, bucket, "deals.csv");
        var perms = (control.Grants ?? []).Select(g => g.Permission?.Value).Order(StringComparer.Ordinal).ToList();
        Ensure(
            perms.SequenceEqual(["FULL_CONTROL"]),
            $"the control ACL should leave the bucket owner with exactly FULL_CONTROL, got {S3Fidelity.Describe(control.Grants)} -- so PutObjectAcl " +
            "itself works and only the PUBLIC form was blocked");

        // --- restore: lift BlockPublicAcls alone and repeat the IDENTICAL call. IgnorePublicAcls and
        // RestrictPublicBuckets stay on, so whatever the call stores is never honoured: nothing turns public.
        await S3Fidelity.PutPab(s3, bucket, acls: false, ignoreAcls: true, policy: true, restrict: true);
        var restored = await S3Fidelity.WhenBlockLifted(
            () => s3.PutObjectAclAsync(new PutObjectAclRequest { BucketName = bucket, Key = "deals.csv", ACL = S3CannedACL.PublicRead }));
        Ensure(
            (int)restored.HttpStatusCode == 200,
            $"with BlockPublicAcls lifted the identical public-read call must succeed, got {Py.Repr((int)restored.HttpStatusCode)}");
        // IgnorePublicAcls keeps an anonymous read refused. The absence of an AllUsers grant is not
        // asserted here, since it may rest on account-level settings rather than the bucket's.
        var anonymous = ctx.S3Client(unsigned: true);
        (code, message) = await S3Fidelity.ErrorPair(() => anonymous.GetObjectAsync(bucket, "deals.csv"), "the call succeeded; real AWS rejects it");
        Ensure(
            code == "AccessDenied",
            $"IgnorePublicAcls=True must keep an anonymous GET refused after the public-read call was accepted, got {Py.Repr(code)}");
        Ensure(message == "Access Denied", $"the anonymous refusal must carry the exact message 'Access Denied'; got {Py.Repr(message)}");
    }
}
