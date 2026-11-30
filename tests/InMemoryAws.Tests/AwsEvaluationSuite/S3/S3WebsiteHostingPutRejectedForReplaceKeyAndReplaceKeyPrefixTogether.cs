// Translated from behavioral/s3/check_s3_website_hosting_put_rejected_for_replace_key_and_replace_key_prefix_together.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-put-rejected-for-replace-key-and-replace-key-prefix-together</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingPutRejectedForReplaceKeyAndReplaceKeyPrefixTogether
{
    private const string Check = "s3-website-hosting-put-rejected-for-replace-key-and-replace-key-prefix-together";
    private const string Expected = "You can only define ReplaceKeyPrefix or ReplaceKey but not both.";

    /// <summary>
    /// A redirect naming both ReplaceKeyWith and ReplaceKeyPrefixWith is InvalidRequest.
    ///
    /// The two rewrite members are mutually exclusive, which the model does not encode; the refusal
    /// and the unchanged stored document are graded together.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-put-rejected-for-replace-key-and-replace-key-prefix-together")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", Check);

        // Positive control: a valid configuration on the same bucket is accepted and reads back.
        var before = await WebsiteControl(s3, bucket);

        var bad = Dict(("IndexDocument", Dict(("Suffix", "index.html"))), ("RoutingRules", new List<object?> { Dict(("Redirect", Dict(("ReplaceKeyWith", "a.html"), ("ReplaceKeyPrefixWith", "moved/")))) }));
        var (code, message) = await ErrorPair(() => PutWebsite(s3, bucket, bad), "the call succeeded; real AWS rejects it, so there is no error to read");
        Ensure(code == "InvalidRequest", $"PutBucketWebsite with both ReplaceKeyWith and ReplaceKeyPrefixWith must be refused with InvalidRequest; got {Py.Repr(code)} for {Py.Repr(bad)}");
        Ensure(message == Expected, $"the InvalidRequest refusal must carry the exact message {Py.Repr(Expected)}; got {Py.Repr(message)}");

        await EnsureWebsiteUnchanged(s3, bucket, before);
    }
}
