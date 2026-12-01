// Translated from behavioral/s3/check_post_object_url_encoded_form_rejected_and_stores_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-url-encoded-form-rejected-and-stores-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectUrlEncodedFormRejectedAndStoresNothing
{
    /// <summary>
    /// A browser POST upload must use the multipart/form-data enclosure type: the same signed
    /// fields sent url-encoded are refused and store no object, while the multipart form stores it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/HTTPPOSTForms.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-url-encoded-form-rejected-and-stores-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // us-east-1 is the one region that refuses a LocationConstraint.
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", "post-object-enctype", "sim2real-postenc-");

        // Path-style forms address the regional endpoint, so a new bucket answers without a redirect.
        var signer = ctx.S3Client(pathStyle: true);
        const string controlKey = "uploads/multipart.txt";
        const string refusedKey = "uploads/urlencoded.txt";
        var control = await S3Fidelity.PresignedPost(ctx, signer, bucket, controlKey);
        var (status, raw) = await S3Fidelity.PostForm(ctx, control.Url, control.Fields, "upload.txt", "multipart bytes"u8.ToArray(), "text/plain");
        Ensure(status == 204, $"the multipart form must be accepted with 204; got {status} {S3Fidelity.Head(raw, 300)}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, controlKey);
        Ensure(stored.SequenceEqual("multipart bytes"u8.ToArray()), $"the multipart upload stored {Py.Repr(stored)}");

        var refused = await S3Fidelity.PresignedPost(ctx, signer, bucket, refusedKey);
        var pairs = refused.Fields.Append(new KeyValuePair<string, string>("file", "url-encoded bytes"));
        var form = Encoding.ASCII.GetBytes(string.Join("&", pairs.Select(p => $"{QuotePlus(p.Key)}={QuotePlus(p.Value)}")));
        (status, _, raw) = await S3Fidelity.Send(ctx, "POST", refused.Url, new Dictionary<string, string> { ["Content-Type"] = "application/x-www-form-urlencoded" }, form);

        // A url-encoded body is read as request parameters, so its policy field names a subresource.
        Ensure(status == 405, $"the url-encoded form must be refused with 405; got {status} {S3Fidelity.Head(raw, 300)}");
        var error = S3Fidelity.XmlFields(raw) ?? throw Fail($"the refusal is not an XML document: {S3Fidelity.Head(raw, 300)}");
        var got = (error.GetValueOrDefault("Code"), error.GetValueOrDefault("Message"), error.GetValueOrDefault("Method"));
        var want = ("MethodNotAllowed", "The specified method is not allowed against this resource.", "POST");
        Ensure(got == want, $"the url-encoded form must be refused as {Py.Repr(want)}; got {Py.Repr(got)}");
        var absent = await S3Fidelity.ErrorPair(() => S3Fidelity.GetBytes(s3, bucket, refusedKey), "expected a refusal, but the call returned the object");
        Ensure(
            absent == ("NoSuchKey", "The specified key does not exist."),
            $"the refused form must store nothing at its key; GetObject answered {S3Fidelity.Repr(absent)}");
        var listed = (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal).ToList();
        Ensure(listed.SequenceEqual([controlKey]), $"the bucket must hold only the multipart upload; got {Py.Repr(listed)}");
    }

    /// <summary><c>urllib.parse.quote_plus(value)</c>, as <c>urlencode</c> encodes each name and value.</summary>
    private static string QuotePlus(string value) => S3Fidelity.Quote(value, string.Empty).Replace("%20", "+", StringComparison.Ordinal);
}
