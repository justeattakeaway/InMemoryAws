// Translated from behavioral/s3/check_s3_website_hosting_put_rejected_for_an_index_suffix_containing_a_slash.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-put-rejected-for-an-index-suffix-containing-a-slash</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingPutRejectedForAnIndexSuffixContainingASlash
{
    private const string Check = "s3-website-hosting-put-rejected-for-an-index-suffix-containing-a-slash";
    private const string Expected = "The IndexDocument Suffix is not well formed";

    /// <summary>
    /// An index suffix containing a slash is InvalidArgument: the suffix is a name, not a path.
    ///
    /// The refused write leaves the previously stored suffix unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-put-rejected-for-an-index-suffix-containing-a-slash")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", Check);

        // Positive control: a valid configuration on the same bucket is accepted and reads back.
        var before = await WebsiteControl(s3, bucket);

        var bad = Dict(("IndexDocument", Dict(("Suffix", "docs/index.html"))));
        var (code, message) = await ErrorPair(() => PutWebsite(s3, bucket, bad), "the call succeeded; real AWS rejects it, so there is no error to read");
        Ensure(code == "InvalidArgument", $"PutBucketWebsite with a Suffix of 'docs/index.html' must be refused with InvalidArgument; got {Py.Repr(code)} for {Py.Repr(bad)}");
        Ensure(message == Expected, $"the InvalidArgument refusal must carry the exact message {Py.Repr(Expected)}; got {Py.Repr(message)}");

        await EnsureWebsiteUnchanged(s3, bucket, before);
    }
}
