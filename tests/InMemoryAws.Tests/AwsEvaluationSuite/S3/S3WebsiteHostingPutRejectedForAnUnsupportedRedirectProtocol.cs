// Translated from behavioral/s3/check_s3_website_hosting_put_rejected_for_an_unsupported_redirect_protocol.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-put-rejected-for-an-unsupported-redirect-protocol</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingPutRejectedForAnUnsupportedRedirectProtocol
{
    private const string Check = "s3-website-hosting-put-rejected-for-an-unsupported-redirect-protocol";
    private const string Expected = "Invalid protocol, protocol can be http or https. If not defined the protocol will be selected automatically.";

    /// <summary>
    /// A redirect-all Protocol other than http or https is InvalidRequest.
    ///
    /// Protocol is an enum in the model but SDKs do not enforce enums client-side, so 'ftp' reaches
    /// the service; the refusal is the service's own, and the earlier document must survive it.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-put-rejected-for-an-unsupported-redirect-protocol")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", Check);

        // Positive control: a valid configuration on the same bucket is accepted and reads back.
        var before = await WebsiteControl(s3, bucket);

        var bad = Dict(("RedirectAllRequestsTo", Dict(("HostName", "example.com"), ("Protocol", "ftp"))));
        var error = await ErrorPair(() => PutWebsite(s3, bucket, bad), "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(error.Code == "InvalidRequest", $"PutBucketWebsite with RedirectAllRequestsTo.Protocol 'ftp' must be refused with InvalidRequest; got {ErrorDictRepr(error)} for {Py.Repr(bad)}");
        Ensure(error.Message == Expected, $"expected the message {Py.Repr(Expected)}, got {Py.Repr(error.Message)}");

        await EnsureWebsiteUnchanged(s3, bucket, before);
    }
}
