// Translated from behavioral/s3/check_browser_form_post_sent_url_encoded_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.browser-form-post-sent-url-encoded-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BrowserFormPostSentUrlEncodedRejected
{
    private const string Check = "browser-form-post-sent-url-encoded-rejected";

    /// <summary>
    /// A browser form POST to a bucket is admitted only as multipart/form-data: the same signed
    /// fields sent url-encoded are refused and store nothing, then succeed once sent as multipart.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/developerguide/sigv4-HTTPPOSTForms.html
    /// </summary>
    [Test]
    [DisplayName("s3.browser-form-post-sent-url-encoded-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-form-enc-").ToLowerInvariant();
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket)); // us-east-1 is the one Region whose CreateBucket takes no LocationConstraint.
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });

        const string controlKey = "uploads/control.txt";
        const string refusedKey = "uploads/refused.txt";
        var controlBody = Encoding.UTF8.GetBytes($"control {Guid.NewGuid():N}");
        var refusedBody = Encoding.UTF8.GetBytes($"refused {Guid.NewGuid():N}");

        var control = await PresignedPost(ctx, s3, bucket, controlKey);
        var (status, body) = await Send(ctx, control, controlBody, multipart: true);
        Ensure(status == 204, $"multipart form POST answered {status}, expected 204: {S3Fidelity.Head(body, 300)}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, controlKey);
        Ensure(stored.SequenceEqual(controlBody), $"the multipart upload stored {Py.Repr(stored)}, not {Py.Repr(controlBody)}");

        var form = await PresignedPost(ctx, s3, bucket, refusedKey);
        (status, body) = await Send(ctx, form, refusedBody, multipart: false);
        var error = S3Fidelity.XmlFields(body) ?? throw Fail($"expected an XML error body, got {S3Fidelity.Head(body, 300)}");
        var fields = new Dictionary<string, object?>
        {
            ["Code"] = error.GetValueOrDefault("Code"),
            ["Message"] = error.GetValueOrDefault("Message"),
            ["Method"] = error.GetValueOrDefault("Method"),
        };
        var expected = new Dictionary<string, object?>
        {
            ["Code"] = "MethodNotAllowed",
            ["Message"] = "The specified method is not allowed against this resource.",
            ["Method"] = "POST",
        };
        Ensure(status == 405 && Py.Equal(fields, expected), $"a url-encoded form POST answered {status} with {Py.Repr(fields)}");

        var headError = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, refusedKey))
            ?? throw Fail($"{Py.Repr(refusedKey)} exists after a refused upload");
        var code = S3Fidelity.HeadError(headError).Code;
        Ensure(code == "404", $"HeadObject after the refused POST gave {Py.Repr(code)}, expected '404'");

        (status, body) = await Send(ctx, form, refusedBody, multipart: true);
        Ensure(status == 204, $"the same fields sent as multipart answered {status}: {S3Fidelity.Head(body, 300)}");
        stored = await S3Fidelity.GetBytes(s3, bucket, refusedKey);
        Ensure(stored.SequenceEqual(refusedBody), $"the resent upload stored {Py.Repr(stored)}, not {Py.Repr(refusedBody)}");
    }

    /// <summary><c>s3.generate_presigned_post(bucket, key, ExpiresIn=600)</c>.</summary>
    private static Task<CreatePresignedPostResponse> PresignedPost(FidelityContext ctx, IAmazonS3 s3, string bucket, string key) =>
        s3.CreatePresignedPostAsync(new CreatePresignedPostRequest
        {
            BucketName = bucket,
            Key = key,
            Expires = ctx.Time.GetUtcNow().UtcDateTime.AddSeconds(600),
        });

    /// <summary><c>_send(ctx, url, fields, payload, multipart=...)</c>: POSTs the form fields and file, multipart or url-encoded.</summary>
    private static async Task<(int Status, byte[] Body)> Send(FidelityContext ctx, CreatePresignedPostResponse form, byte[] payload, bool multipart)
    {
        if (multipart)
        {
            return await S3Fidelity.PostForm(ctx, form.Url, [.. form.Fields], "f.txt", payload, "text/plain");
        }

        var pairs = form.Fields.Append(new KeyValuePair<string, string>("file", Encoding.UTF8.GetString(payload)));
        var data = Encoding.ASCII.GetBytes(string.Join("&", pairs.Select(p => $"{QuotePlus(p.Key)}={QuotePlus(p.Value)}")));
        var (status, _, body) = await S3Fidelity.Send(ctx, "POST", form.Url, new Dictionary<string, string> { ["Content-Type"] = "application/x-www-form-urlencoded" }, data);
        return (status, body);
    }

    /// <summary><c>urllib.parse.quote_plus(value)</c>, as <c>urlencode</c> encodes each name and value.</summary>
    private static string QuotePlus(string value) => S3Fidelity.Quote(value, string.Empty).Replace("%20", "+", StringComparison.Ordinal);
}
