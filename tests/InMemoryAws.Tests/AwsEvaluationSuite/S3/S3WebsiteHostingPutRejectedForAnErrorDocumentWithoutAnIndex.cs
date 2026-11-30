// Translated from behavioral/s3/check_s3_website_hosting_put_rejected_for_an_error_document_without_an_index.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-put-rejected-for-an-error-document-without-an-index</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingPutRejectedForAnErrorDocumentWithoutAnIndex
{
    private const string Expected = "A value for IndexDocument Suffix must be provided if RedirectAllRequestsTo is empty";

    /// <summary>
    /// An ErrorDocument with no IndexDocument is InvalidArgument: the index suffix is mandatory
    /// unless RedirectAllRequestsTo stands in for it, and a valid ErrorDocument does not excuse it.
    ///
    /// The refused write leaves the previously stored configuration unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-put-rejected-for-an-error-document-without-an-index")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", null);

        // Positive control: a valid configuration on the same bucket is accepted and reads back.
        var before = await WebsiteControl(s3, bucket);

        var bad = Dict(("ErrorDocument", Dict(("Key", "error.html"))));
        var (code, message) = await ErrorPair(() => PutWebsite(s3, bucket, bad), "the call succeeded; real AWS rejects it, so there is no error to read");
        Ensure(code == "InvalidArgument", $"PutBucketWebsite with an ErrorDocument but no IndexDocument must be refused with InvalidArgument; got {Py.Repr(code)} for {Py.Repr(bad)}");
        Ensure(message == Expected, $"the InvalidArgument refusal must carry the exact message {Py.Repr(Expected)}; got {Py.Repr(message)}");

        await EnsureWebsiteUnchanged(s3, bucket, before);
    }
}
