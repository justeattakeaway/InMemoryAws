// Translated from behavioral/s3/check_s3_pab_block_public_acls_rejects_public_read_put_object_on_an_acl_enabled_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-block-public-acls-rejects-public-read-put-object-on-an-acl-enabled-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabBlockPublicAclsRejectsPublicReadPutObjectOnAnAclEnabledBucket
{
    /// <summary>
    /// BlockPublicAcls alone refuses a public-read PutObject on an ACL-enabled bucket with
    /// AccessDenied, while a private canned ACL in the same shape is accepted; lifting the block makes
    /// the identical public-read call succeed.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-block-public-acls-rejects-public-read-put-object-on-an-acl-enabled-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-objacl-", r => r.ObjectOwnership = ObjectOwnership.ObjectWriter);
        const string key = "public.txt";

        var callerArn = ctx.CallerArn;
        var partition = callerArn.Split(':')[1];
        var expected = S3Fidelity.PublicAclRefusal(ctx, "PutObject", $"arn:{partition}:s3:::{bucket}/{key}");
        var got = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "p", CannedACL = S3CannedACL.PublicRead }),
            "the call succeeded; real AWS rejects it");
        Ensure(
            got == ("AccessDenied", expected),
            $"a public-read PutObject under BlockPublicAcls on an ACL-enabled bucket must be AccessDenied with the exact BlockPublicAcls message; got {S3Fidelity.Repr(got)}");
        var head = (await S3Fidelity.HeadError(s3, bucket, key, "the call succeeded; real AWS rejects it")).Code;
        Ensure(head == "404", $"the refused PutObject must have stored nothing; HeadObject gave {Py.Repr(head)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "private.txt", ContentBody = "q", CannedACL = S3CannedACL.Private });
        var body = await S3Fidelity.GetBytes(s3, bucket, "private.txt");
        Ensure(body.SequenceEqual("q"u8.ToArray()), $"a private-ACL PutObject must be accepted and read back; got {Py.Repr(body)}");

        // Lift BlockPublicAcls alone; the other three guards stay on so nothing turns public besides
        // the one grant under test, and the identical call that was just refused now succeeds.
        await S3Fidelity.PutPab(s3, bucket, acls: false, ignoreAcls: true, policy: true, restrict: true);
        var restored = await S3Fidelity.WhenBlockLifted(() => s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "p", CannedACL = S3CannedACL.PublicRead }));
        Ensure(
            (int)restored.HttpStatusCode == 200,
            $"with BlockPublicAcls lifted the identical public-read PutObject must succeed; got {Py.Repr((int)restored.HttpStatusCode)}");

        // IgnorePublicAcls stays on, so whether the stored ACL shows an AllUsers grant rests on that
        // separate, still-enabled setting rather than on BlockPublicAcls: not asserted here.
    }
}
