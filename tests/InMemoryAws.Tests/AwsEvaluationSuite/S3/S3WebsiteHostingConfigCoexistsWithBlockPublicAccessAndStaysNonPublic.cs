// Translated from behavioral/s3/check_s3_website_hosting_config_coexists_with_block_public_access_and_stays_non_public.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-config-coexists-with-block-public-access-and-stays-non-public</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingConfigCoexistsWithBlockPublicAccessAndStaysNonPublic
{
    private const string Check = "s3-website-hosting-config-coexists-with-block-public-access-and-stays-non-public";

    /// <summary>
    /// A website document is accepted on a fully blocked, SSE-S3, TLS-only bucket that stays non-public.
    ///
    /// Writing the website must not loosen BlockPublicAccess, make the bucket public or drop SSE-S3.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-config-coexists-with-block-public-access-and-stays-non-public")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", Check);
        var flags = Block(acls: true, ignoreAcls: true, policy: true, restrict: true);
        await s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest { BucketName = bucket, PublicAccessBlockConfiguration = flags });
        await s3.PutBucketEncryptionAsync(new PutBucketEncryptionRequest
        {
            BucketName = bucket,
            ServerSideEncryptionConfiguration = new ServerSideEncryptionConfiguration
            {
                ServerSideEncryptionRules =
                [
                    new ServerSideEncryptionRule
                    {
                        ServerSideEncryptionByDefault = new ServerSideEncryptionByDefault { ServerSideEncryptionAlgorithm = "AES256" },
                    },
                ],
            },
        });
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = EnforceSslPolicy(bucket, "DenyInsecureTransport").ToJsonString() });

        await PutWebsite(s3, bucket, IndexOnlyWebsite());

        var site = await Website(s3, bucket);
        Ensure(Py.Equal(site, IndexOnlyWebsite()), $"the website document must be stored on a fully blocked bucket; got {Py.Repr(site)}");
        var bpa = (await s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = bucket })).PublicAccessBlockConfiguration;
        var got = Dict(
            ("BlockPublicAcls", bpa?.BlockPublicAcls),
            ("IgnorePublicAcls", bpa?.IgnorePublicAcls),
            ("BlockPublicPolicy", bpa?.BlockPublicPolicy),
            ("RestrictPublicBuckets", bpa?.RestrictPublicBuckets));
        var want = Dict(("BlockPublicAcls", true), ("IgnorePublicAcls", true), ("BlockPublicPolicy", true), ("RestrictPublicBuckets", true));
        Ensure(Py.Equal(got, want), $"writing the website must not loosen BlockPublicAccess; got {Py.Repr(got)}");
        var isPublic = await PolicyIsPublic(s3, bucket);
        Ensure(
            isPublic == false,
            $"a website bucket whose only policy is a TLS Deny is not public; PolicyStatus is {Py.Repr(Dict(("IsPublic", isPublic)))}");
        var encryption = (await s3.GetBucketEncryptionAsync(new GetBucketEncryptionRequest { BucketName = bucket })).ServerSideEncryptionConfiguration;
        var alg = encryption.ServerSideEncryptionRules[0].ServerSideEncryptionByDefault.ServerSideEncryptionAlgorithm?.Value;
        Ensure(alg == "AES256", $"default encryption must stay SSE-S3 beside the website; got {Py.Repr(alg)}");
    }
}
