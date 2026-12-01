// Translated from behavioral/s3/check_s3_pab_restrict_public_buckets_denies_anonymous_get_through_a_public_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-restrict-public-buckets-denies-anonymous-get-through-a-public-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabRestrictPublicBucketsDeniesAnonymousGetThroughAPublicPolicy
{
    /// <summary>
    /// With RestrictPublicBuckets on, an unsigned GetObject through a policy S3 reports as public
    /// (Principal "*" with a secret-Referer condition, IsPublic true) fails with AccessDenied 'Access
    /// Denied'; once the block is cleared the same GET returns the object's exact bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-restrict-public-buckets-denies-anonymous-get-through-a-public-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.AclBucket(ctx, "sim2real-scn-pab-rpb-", "s3-pab-restrict-public-buckets-denies-anonymous-get-through-a-public-policy");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "sales/2026.csv", InputStream = new MemoryStream(Body) });
        // Only requests carrying this per-run secret as Referer may read through the grant.
        var referer = S3Fidelity.TokenUrlSafe();
        await S3Fidelity.PutPab(s3, bucket, acls: true, ignoreAcls: true, policy: false, restrict: true);
        await S3Fidelity.PollFor(
            () => S3Fidelity.Outcome(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = S3Fidelity.PublicReadPolicy(bucket, referer).ToJsonString() })),
            o => o == S3Fidelity.Ok,
            "the public policy is accepted once BlockPublicPolicy is cleared");
        var isPublic = await S3Fidelity.PolicyIsPublic(s3, bucket);
        Ensure(isPublic == true, $"precondition: the stored policy is public; got {{'IsPublic': {Py.Repr(isPublic)}}}");

        var (code, message) = await S3Fidelity.ErrorPair(
            () => S3Fidelity.AnonymousProbe(ctx, referer).GetObjectAsync(bucket, "sales/2026.csv"),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            code == "AccessDenied",
            $"with RestrictPublicBuckets True an unsigned GET through a public policy must be AccessDenied; got {Py.Repr(code)}");
        Ensure(message == "Access Denied", $"unexpected AccessDenied message; got {Py.Repr(message)}");

        await S3Fidelity.PutPab(s3, bucket, acls: true, ignoreAcls: true, policy: false, restrict: false);
        await S3Fidelity.PollFor(
            () => S3Fidelity.Outcome(async () => (await S3Fidelity.AnonymousProbe(ctx, referer).GetObjectAsync(bucket, "sales/2026.csv")).Dispose()),
            o => o == S3Fidelity.Ok,
            "an unsigned GET succeeds once RestrictPublicBuckets is cleared");
        var got = await S3Fidelity.GetBytes(S3Fidelity.AnonymousProbe(ctx, referer), bucket, "sales/2026.csv");
        Ensure(got.SequenceEqual(Body), $"the unsigned GET must return the object's exact bytes; got {Py.Repr(got)}");
    }

    private static readonly byte[] Body = "region,revenue\nus,100\n"u8.ToArray();
}
