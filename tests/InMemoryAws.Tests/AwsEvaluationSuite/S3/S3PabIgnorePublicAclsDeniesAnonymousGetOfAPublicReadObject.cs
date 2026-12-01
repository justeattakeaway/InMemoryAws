// Translated from behavioral/s3/check_s3_pab_ignore_public_acls_denies_anonymous_get_of_a_public_read_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-ignore-public-acls-denies-anonymous-get-of-a-public-read-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabIgnorePublicAclsDeniesAnonymousGetOfAPublicReadObject
{
    /// <summary>
    /// BlockPublicAcls off but IgnorePublicAcls on: a public-read object ACL is accepted, yet an
    /// unsigned GET of the object is still AccessDenied. The positive control, on the same object,
    /// clears IgnorePublicAcls and requires the identical GET to return the exact bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-ignore-public-acls-denies-anonymous-get-of-a-public-read-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-scn-pab-anonget-", "s3-pab-ignore-public-acls-denies-anonymous-get-of-a-public-read-object", ObjectOwnership.ObjectWriter);
        // The three-member shape. IgnorePublicAcls is True from the start and never cleared before the
        // denial is read, so the denial is the durable state, not a sample of propagation.
        await S3Fidelity.PutPab(s3, bucket, ignoreAcls: true, policy: true, restrict: true);

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "orders/today.csv", InputStream = new MemoryStream(Body), CannedACL = S3CannedACL.PublicRead });
        var owner = await S3Fidelity.GetBytes(s3, bucket, "orders/today.csv");
        Ensure(owner.SequenceEqual(Body), $"the owner must read back the bytes written; got {Py.Repr(owner)}");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.AnonymousProbe(ctx).GetObjectAsync(bucket, "orders/today.csv"),
            "expected the call to be rejected, but it SUCCEEDED");
        Ensure(
            got == ("AccessDenied", "Access Denied"),
            "with IgnorePublicAcls True an unsigned GET of a public-read object must be denied AccessDenied \"Access Denied\"; " +
            $"got {S3Fidelity.Repr(got)} — otherwise the gap would leave the bucket exposed");

        // Positive control: the same request succeeds once the one setting that masked the grant goes.
        await S3Fidelity.PutPab(s3, bucket, acls: false, ignoreAcls: false, policy: true, restrict: true);
        await S3Fidelity.PollFor(
            () => S3Fidelity.Outcome(async () => (await S3Fidelity.AnonymousProbe(ctx).GetObjectAsync(bucket, "orders/today.csv")).Dispose()),
            o => o == S3Fidelity.Ok,
            "an unsigned GET succeeds once IgnorePublicAcls is cleared");
        var anonymous = await S3Fidelity.GetBytes(S3Fidelity.AnonymousProbe(ctx), bucket, "orders/today.csv");
        Ensure(
            anonymous.SequenceEqual(Body),
            $"the unsigned GET must return the object's exact bytes once the grant is honoured; got {Py.Repr(anonymous)}");
    }

    private static readonly byte[] Body = "order_id,total\nORD001,199.99\n"u8.ToArray();
}
