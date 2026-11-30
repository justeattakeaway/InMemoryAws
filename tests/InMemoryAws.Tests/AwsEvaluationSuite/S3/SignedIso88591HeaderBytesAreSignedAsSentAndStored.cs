// Translated from behavioral/s3/check_signed_iso_8859_1_header_bytes_are_signed_as_sent_and_stored.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.signed-iso-8859-1-header-bytes-are-signed-as-sent-and-stored</summary>
[Category("AwsEvaluationSuite")]
public sealed class SignedIso88591HeaderBytesAreSignedAsSentAndStored
{
    private const string Check = "signed-iso-8859-1-header-bytes-are-signed-as-sent-and-stored";
    private const string SignatureMessage = "The request signature we calculated does not match the signature you provided. Check your key and signing method.";
    private const string Disposition = "attachment; filename=\"résumé.pdf\"";
    private const string Author = "José Núñez";

    /// <summary>S3 answers a non-ASCII user metadata value RFC 2047 encoded, as UTF-8.</summary>
    private const string AuthorRead = "=?UTF-8?Q?Jos=C3=A9_N=C3=BA=C3=B1ez?=";

    /// <summary>
    /// ISO-8859-1 header bytes are signed as sent: that PutObject is stored, Content-Disposition read
    /// back as sent and x-amz-meta RFC 2047 encoded; signed over their UTF-8 form it is refused.
    /// </summary>
    /// <remarks>
    /// The reads are made over raw HTTP and their headers read as botocore reads them (each character a
    /// byte as sent), as the .NET SDK's own response handling might not leave a header value as sent.
    /// </remarks>
    [Test]
    [DisplayName("s3.signed-iso-8859-1-header-bytes-are-signed-as-sent-and-stored")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-hdr-");
        var extra = new Dictionary<string, string>
        {
            ["Content-Type"] = "application/pdf",
            ["Content-Disposition"] = Disposition,
            ["x-amz-meta-author"] = Author,
        };
        var pdf = "%PDF-1.4 sample"u8.ToArray();

        var (status, body) = await S3SignedHeaderValues.SignedPut(ctx, bucket, "docs/utf8.pdf", pdf, extra, S3SignedHeaderValues.Trimmed, Encoding.UTF8);
        Ensure(status == 403, $"a signature over the UTF-8 form answered {status}: {S3Fidelity.Head(body, 400)}");
        var got = S3SignedHeaderValues.ErrorXml(body);
        Ensure(got == ("SignatureDoesNotMatch", SignatureMessage), $"refusal was {S3Fidelity.Repr(got)}");
        got = await S3Fidelity.ClientError(() => S3Fidelity.HeadObject(s3, bucket, "docs/utf8.pdf"), "expected the call to be refused, but it succeeded");
        Ensure(got == ("404", "Not Found"), $"the refused PutObject left an object: HeadObject {S3Fidelity.Repr(got)}");

        (status, body) = await S3SignedHeaderValues.SignedPut(ctx, bucket, "docs/sent.pdf", pdf, extra, S3SignedHeaderValues.Trimmed, Encoding.Latin1);
        Ensure(status == 200, $"the PutObject signed over the sent bytes answered {status}: {S3Fidelity.Head(body, 400)}");
        var head = await S3Fidelity.RawObject(ctx, HttpMethod.Head, bucket, "docs/sent.pdf");
        var headGot = (head.Header("content-disposition"), Metadata(head));
        Ensure(
            Py.Equal(headGot, (Disposition, new Dictionary<string, string> { ["author"] = AuthorRead })),
            $"HeadObject returned {Py.Repr(headGot)}");
        var obj = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, "docs/sent.pdf");
        var objGot = (obj.Header("content-disposition"), Metadata(obj), obj.Body);
        var want = (Disposition, new Dictionary<string, string> { ["author"] = AuthorRead }, pdf);
        Ensure(Py.Equal(objGot, want), $"GetObject returned {Py.Repr(objGot)}, expected {Py.Repr(want)}");
    }

    /// <summary>The response's <c>Metadata</c> as botocore builds it: each <c>x-amz-meta-*</c> header by its suffix.</summary>
    private static Dictionary<string, string> Metadata(RawS3Answer answer) =>
        answer.Headers.Where(h => h.Key.StartsWith("x-amz-meta-", StringComparison.Ordinal))
            .ToDictionary(h => h.Key["x-amz-meta-".Length..], h => h.Value);
}
