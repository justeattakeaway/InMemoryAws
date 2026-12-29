// Translated from behavioral/s3/check_post_object_cache_control_and_disposition_fields_are_served_on_get.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.post-object-cache-control-and-disposition-fields-are-served-on-get</summary>
[Category("AwsEvaluationSuite")]
public sealed class PostObjectCacheControlAndDispositionFieldsAreServedOnGet
{
    private const string Check = "post-object-cache-control-and-disposition-fields-are-served-on-get";
    private const string Boundary = "headerformedge";

    /// <summary>
    /// The headers a GetObject answers with, as sent: the SDK reads them through .NET's typed headers, which
    /// rewrite Cache-Control's directives in an order of their own.
    /// </summary>
    private static async Task<Dictionary<string, string>> ServedHeaders(FidelityContext ctx, string bucket, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(S3Fidelity.Presign(ctx, "GET", bucket, key, 600)));
        using var response = await ctx.RawHttpClient(AwsServiceType.S3).SendAsync(request);
        Ensure((int)response.StatusCode == 200, $"GetObject of the upload answered HTTP {(int)response.StatusCode}");
        return response.Headers.NonValidated.Concat(response.Content.Headers.NonValidated)
            .ToDictionary(h => h.Key.ToLowerInvariant(), h => h.Value.ToString(), StringComparer.Ordinal);
    }

    /// <summary>
    /// Cache-Control, Content-Disposition and Content-Type form fields of a browser POST upload are
    /// stored as the object's headers: GetObject serves them, and a form without them stores none.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/RESTObjectPOST.html
    /// </summary>
    [Test]
    [DisplayName("s3.post-object-cache-control-and-disposition-fields-are-served-on-get")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-posthdr-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var payload = "report,total\nq4,42\n"u8.ToArray();
        (string Name, string Value)[] wanted =
        [
            ("Cache-Control", "private, max-age=90"),
            ("Content-Disposition", "attachment; filename=\"q4-report.csv\""),
            ("Content-Type", "text/csv"),
        ];

        const string key = "exports/q4.csv";
        var (status, raw) = await S3FieldForms.Submit(ctx, s3, bucket, key, wanted, payload, Boundary);
        Ensure(status == 204, $"the form carrying REST header fields got HTTP {status}: {S3Fidelity.Head(raw, 300)}");
        var sent = await ServedHeaders(ctx, bucket, key);
        using (var got = await s3.GetObjectAsync(bucket, key))
        {
            (string Name, string? Value)[] served =
            [
                ("Cache-Control", sent.GetValueOrDefault("cache-control")),
                ("Content-Disposition", sent.GetValueOrDefault("content-disposition")),
                ("Content-Type", sent.GetValueOrDefault("content-type")),
            ];
            Ensure(served.SequenceEqual(wanted.Select(w => (w.Name, (string?)w.Value))), $"GetObject serves {Py.Repr(served)}, expected the form's fields {Py.Repr(wanted)}");
            var body = await S3Fidelity.ReadBody(got);
            Ensure(body.SequenceEqual(payload), $"the upload reads back as {Py.Repr(body)}, expected {Py.Repr(payload)}");
            var metadata = S3Fidelity.UserMetadata(got.Metadata);
            Ensure(metadata.Count == 0, $"the REST header fields also landed as user metadata: {Py.Repr(metadata)}");
        }

        const string plainKey = "exports/plain.csv";
        (status, raw) = await S3FieldForms.Submit(ctx, s3, bucket, plainKey, [], payload, Boundary);
        Ensure(status == 204, $"the form without header fields got HTTP {status}: {S3Fidelity.Head(raw, 300)}");
        var (plain, headers) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectMetadataAsync(bucket, plainKey));
        var leaked = headers.Where(h => h.Key is "cache-control" or "content-disposition").ToDictionary(h => h.Key, h => h.Value);
        Ensure(leaked.Count == 0, $"an upload without those fields carries {Py.Repr(leaked)}");
        Ensure(
            plain.Headers.ContentType == "binary/octet-stream",
            $"an upload without a Content-Type field is stored as {Py.Repr(plain.Headers.ContentType)}");
    }
}
