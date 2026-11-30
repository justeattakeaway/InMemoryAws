// Translated from behavioral/s3/check_s3_website_hosting_put_rejected_with_no_such_bucket_for_a_missing_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-put-rejected-with-no-such-bucket-for-a-missing-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingPutRejectedWithNoSuchBucketForAMissingBucket
{
    private const string Check = "s3-website-hosting-put-rejected-with-no-such-bucket-for-a-missing-bucket";
    private const string RoutingRulesMessage = "A value for IndexDocument Suffix must be provided if RedirectAllRequestsTo is empty";

    /// <summary>
    /// PutBucketWebsite on a missing bucket is NoSuchBucket even with a body that is itself
    /// invalid: bucket existence is checked before the body. The refused put leaves the bucket
    /// absent from the listing, and a valid body still succeeds once the bucket exists.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-put-rejected-with-no-such-bucket-for-a-missing-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var real = await AclBucket(ctx, "sim2real-scn-web-", Check);
        var missing = real + "-absent";
        var badCfg = Dict(("RoutingRules", new List<object?> { Dict(("Redirect", Dict(("ReplaceKeyPrefixWith", "moved/")))) }));
        const string succeeded = "the call succeeded; real AWS rejects it, so there is no error to read";

        var control = await ErrorPair(() => PutWebsite(s3, real, badCfg), succeeded);
        Ensure(
            control == ("InvalidArgument", RoutingRulesMessage),
            $"routing rules with no index document must be InvalidArgument {Py.Repr(RoutingRulesMessage)} " +
            "against the bucket that exists, so the missing-bucket case below breaks only the " +
            $"bucket; got {Repr(control)}");

        var err = await ErrorPair(() => PutWebsite(s3, missing, badCfg), succeeded);
        Ensure(
            err == ("NoSuchBucket", "The specified bucket does not exist"),
            $"PutBucketWebsite on the nonexistent bucket {Py.Repr(missing)} must be NoSuchBucket even " +
            "carrying the same invalid body that is InvalidArgument against an existing bucket, " +
            $"because bucket existence is checked first; got {Repr(err)}");
        var listed = await S3CoreFidelity.ListBucketNames(s3, missing);
        Ensure(listed.Count == 0, $"the refused put must not have created {Py.Repr(missing)}; ListBuckets shows {Py.Repr(listed)}");

        var cfg = IndexOnlyWebsite();
        await PutWebsite(s3, real, cfg);
        var got = await Website(s3, real);
        Ensure(Py.Equal(got, cfg), $"the positive control put on {Py.Repr(real)} must read back {Py.Repr(cfg)}; got {Py.Repr(got)}");
    }
}
