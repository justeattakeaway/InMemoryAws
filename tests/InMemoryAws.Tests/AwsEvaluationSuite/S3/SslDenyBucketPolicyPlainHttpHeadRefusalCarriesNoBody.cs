// Translated from behavioral/s3/check_ssl_deny_bucket_policy_plain_http_head_refusal_carries_no_body.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.ssl-deny-bucket-policy-plain-http-head-refusal-carries-no-body</summary>
[Category("AwsEvaluationSuite")]
public sealed class SslDenyBucketPolicyPlainHttpHeadRefusalCarriesNoBody
{
    /// <summary>
    /// A SecureTransport-deny bucket policy refuses a signed plain-HTTP GET with an AccessDenied body,
    /// and the identically signed plain-HTTP HEAD with no body at all, since HEAD never carries one;
    /// TLS keeps serving both verbs, and deleting the policy restores plain HTTP on both.
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.SecureTransport, "aws:SecureTransport is always true, so the Deny-unless-TLS bucket policy never refuses the plain-HTTP GET and HEAD")]
    [DisplayName("s3.ssl-deny-bucket-policy-plain-http-head-refusal-carries-no-body")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.HardenedBucket(ctx, "sim2real-cfmt-ssl-", b => S3Fidelity.EnforceSslPolicy(b, "DenyNonSSL"), tag: "true");
        const string key = "onyx-test/index.html";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(IndexHtml), ContentType = "text/html" });

        var getUrl = S3Fidelity.Presign(ctx, "GET", bucket, key, 900);
        var headUrl = S3Fidelity.Presign(ctx, "HEAD", bucket, key, 900);
        Ensure(
            getUrl.StartsWith("https://", StringComparison.Ordinal) && headUrl.StartsWith("https://", StringComparison.Ordinal),
            $"a presigned URL is not TLS: {Py.Repr(getUrl[..40])} {Py.Repr(headUrl[..40])}");
        var plainGet = S3Fidelity.AsHttp(getUrl);
        var plainHead = S3Fidelity.AsHttp(headUrl);

        // Positive control, both verbs: the policy's Condition is on the scheme, not the verb, so
        // neither GET nor HEAD is touched over TLS.
        var tlsGet = await S3Fidelity.Send(ctx, "GET", getUrl);
        Ensure(
            tlsGet.Status == 200 && tlsGet.Body.SequenceEqual(IndexHtml),
            $"the TLS GET was refused or wrong: {Py.Repr(tlsGet.Status)} {Py.Repr(tlsGet.Body.Take(200).ToArray())}");
        var tlsHead = await S3Fidelity.Send(ctx, "HEAD", headUrl);
        Ensure(tlsHead.Status == 200, $"the TLS HEAD was refused: {Py.Repr(tlsHead.Status)}");
        var length = tlsHead.Headers.GetValueOrDefault("content-length");
        Ensure(
            length == IndexHtml.Length.ToString(CultureInfo.InvariantCulture),
            $"the TLS HEAD reported Content-Length {Py.Repr(length)}, expected {Py.Repr(IndexHtml.Length)}");

        var refusedGet = await S3Fidelity.Send(ctx, "GET", plainGet);
        Ensure(
            refusedGet.Status == 403,
            $"the plain-HTTP GET was not refused: {Py.Repr(refusedGet.Status)} {Py.Repr(Encoding.UTF8.GetString(refusedGet.Body.Take(200).ToArray()))}");
        var (code, message) = S3Fidelity.XmlCodeMessage(refusedGet.Body);
        Ensure(code == "AccessDenied", $"the plain-HTTP GET refusal reads {Py.Repr(code)}, expected 'AccessDenied'");
        // The request is SigV4-signed, so the refusal names the signing principal and the explicit
        // deny, not the generic "Access Denied" an unsigned request would get.
        var expectedMessage = S3Fidelity.ExplicitDenyRefusal(ctx, "GetObject", $"arn:aws:s3:::{bucket}/{key}");
        Ensure(message == expectedMessage, $"the plain-HTTP GET refusal message reads {Py.Repr(message)}, expected {Py.Repr(expectedMessage)}");
        Ensure(refusedGet.Body.AsSpan().IndexOf(IndexHtml) < 0, "the GET refusal body carries the object's bytes");

        // The identically signed HEAD is refused the same way, but a HEAD response never carries a
        // body — so the refusal that names AccessDenied on GET is silent on HEAD: 403 and nothing else.
        var refusedHead = await S3Fidelity.Send(ctx, "HEAD", plainHead);
        Ensure(refusedHead.Status == 403, $"the plain-HTTP HEAD was not refused: {Py.Repr(refusedHead.Status)}");
        Ensure(refusedHead.Body.Length == 0, $"the plain-HTTP HEAD refusal carries a body: {Py.Repr(refusedHead.Body.Take(200).ToArray())}");

        // Repair the one thing: without the policy, plain HTTP is served again on both verbs.
        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        var gone = await S3Fidelity.RawError(ctx, "GET", $"{bucket}?policy");
        Ensure(
            (gone.Code, gone.Message) == ("NoSuchBucketPolicy", "The bucket policy does not exist"),
            $"the deleted policy still reads back ({Py.Repr(gone.Code)}, {Py.Repr(gone.Message)})");
        var served = await S3Fidelity.PollFor(
            async () =>
            {
                var (status, _, body) = await S3Fidelity.Send(ctx, "GET", plainGet);
                return (status, body.Take(300).ToArray());
            },
            r => r.status == 200,
            "the plain-HTTP GET to succeed once the policy is gone",
            PolicyDeadlineSeconds,
            10);
        Ensure(served.Item2.SequenceEqual(IndexHtml), $"the plain-HTTP GET returned {Py.Repr(served.Item2.Take(80).ToArray())}");
        var headStatus = await S3Fidelity.PollFor(
            async () => (await S3Fidelity.Send(ctx, "HEAD", plainHead)).Status,
            status => status == 200,
            "the plain-HTTP HEAD to succeed once the policy is gone",
            PolicyDeadlineSeconds,
            10);
        Ensure(headStatus == 200, $"the plain-HTTP HEAD after repair still reads {Py.Repr(headStatus)}");
    }

    /// <summary>S3 applies a bucket-policy change eventually; the poll ceiling for the deletion to take effect.</summary>
    private const double PolicyDeadlineSeconds = 600;

    private static readonly byte[] IndexHtml = "<!DOCTYPE html>\n<html><head><title>Tenant Application</title></head>\n<body><h1>Welcome</h1></body>\n</html>"u8.ToArray();
}
