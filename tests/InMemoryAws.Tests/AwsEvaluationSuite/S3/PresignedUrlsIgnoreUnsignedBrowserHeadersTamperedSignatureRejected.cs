// Translated from behavioral/s3/check_presigned_urls_ignore_unsigned_browser_headers_tampered_signature_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Security.Cryptography;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.presigned-urls-ignore-unsigned-browser-headers-tampered-signature-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PresignedUrlsIgnoreUnsignedBrowserHeadersTamperedSignatureRejected
{
    private const string Check = "presigned-urls-ignore-unsigned-browser-headers-tampered-signature-rejected";
    private const string Origin = "https://app.example.com";
    private const string Mismatch = "The request signature we calculated does not match the signature you provided. Check your key and signing method.";

    private static readonly Dictionary<string, string> Browser = new(StringComparer.Ordinal)
    {
        ["Sec-Fetch-Site"] = "cross-site",
        ["Sec-Fetch-Mode"] = "cors",
        ["Sec-Fetch-Dest"] = "empty",
    };

    private static readonly SortedDictionary<string, string> CorsWant = new(StringComparer.Ordinal)
    {
        ["access-control-allow-origin"] = Origin,
        ["access-control-allow-methods"] = "GET, PUT",
        ["access-control-expose-headers"] = "ETag",
        ["access-control-max-age"] = "300",
        ["access-control-allow-credentials"] = "true",
    };

    /// <summary>
    /// Presigned PUT and GET URLs signed over host only succeed with unsigned browser headers, with
    /// and without Origin; Origin adds the CORS rule's headers, and a changed signature is refused 403.
    /// </summary>
    [Test]
    [DisplayName("s3.presigned-urls-ignore-unsigned-browser-headers-tampered-signature-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-presign-");
        const string key = "upload/report.bin";
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutCORSConfigurationAsync(new PutCORSConfigurationRequest
        {
            BucketName = bucket,
            Configuration = new CORSConfiguration
            {
                Rules =
                [
                    new CORSRule
                    {
                        AllowedOrigins = [Origin],
                        AllowedMethods = ["GET", "PUT"],
                        AllowedHeaders = ["*"],
                        ExposeHeaders = ["ETag"],
                        MaxAgeSeconds = 300,
                    },
                ],
            },
        });

        // signer: a path-style SigV4 client's generate_presigned_url.
        var putUrl = S3Fidelity.Presign(ctx, "PUT", bucket, key, 900, pathStyle: true);
        var getUrl = S3Fidelity.Presign(ctx, "GET", bucket, key, 900, pathStyle: true);
        foreach (var (name, url) in new[] { ("PUT", putUrl), ("GET", getUrl) })
        {
            var signed = string.Join(";", S3Fidelity.SignedHeaderNames(url));
            Ensure(signed == "host", $"presigned {name} URL signs headers {Py.Repr(signed)}, expected 'host'");
        }

        var withOrigin = With(Browser, ("Origin", Origin), ("Content-Type", "application/octet-stream"));
        var body1 = "first body sent with an Origin header\n"u8.ToArray();
        var (status, headers, raw) = await S3Fidelity.Send(ctx, "PUT", putUrl, withOrigin, body1);
        Ensure(status == 200, $"presigned PUT with browser headers and Origin answered {status}: {Py.Repr(raw)}");
        Ensure(headers.GetValueOrDefault("etag") == Md5(body1), $"presigned PUT returned ETag {Py.Repr(headers.GetValueOrDefault("etag"))}");
        Ensure(Cors(headers).SequenceEqual(CorsWant), $"presigned PUT with Origin returned CORS headers {Py.Repr(Cors(headers))}");

        var body2 = "second body, sent with no Origin header at all\n"u8.ToArray();
        var noOrigin = With(Browser, ("Content-Type", "application/octet-stream"));
        (status, headers, raw) = await S3Fidelity.Send(ctx, "PUT", putUrl, noOrigin, body2);
        Ensure(status == 200, $"presigned PUT with browser headers and no Origin answered {status}: {Py.Repr(raw)}");
        Ensure(headers.GetValueOrDefault("etag") == Md5(body2), $"presigned PUT without Origin returned ETag {Py.Repr(headers.GetValueOrDefault("etag"))}");
        Ensure(Cors(headers).Count == 0, $"presigned PUT without Origin returned CORS headers {Py.Repr(Cors(headers))}");

        (status, headers, raw) = await S3Fidelity.Send(ctx, "GET", getUrl, With(Browser, ("Origin", Origin)));
        Ensure(status == 200 && raw.AsSpan().SequenceEqual(body2), $"presigned GET with Origin answered {status}: {Py.Repr(raw)}");
        Ensure(Cors(headers).SequenceEqual(CorsWant), $"presigned GET with Origin returned CORS headers {Py.Repr(Cors(headers))}");
        (status, headers, raw) = await S3Fidelity.Send(ctx, "GET", getUrl, With(Browser));
        Ensure(status == 200 && raw.AsSpan().SequenceEqual(body2), $"presigned GET without Origin answered {status}: {Py.Repr(raw)}");
        Ensure(Cors(headers).Count == 0, $"presigned GET without Origin returned CORS headers {Py.Repr(Cors(headers))}");

        var body3 = "third body, under a changed signature\n"u8.ToArray();
        (status, _, raw) = await S3Fidelity.Send(ctx, "PUT", Tamper(putUrl), withOrigin, body3);
        var got = (status, S3Fidelity.XmlCodeMessage(raw));
        Ensure(got == (403, ("SignatureDoesNotMatch", Mismatch)), $"presigned PUT with a changed signature answered ({status}, {S3Fidelity.Repr(got.Item2)[1..]}");
        var stored = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(stored.AsSpan().SequenceEqual(body2), $"after the refused PUT the object holds {Py.Repr(stored)}, expected body2");
        (status, _, raw) = await S3Fidelity.Send(ctx, "GET", Tamper(getUrl), With(Browser, ("Origin", Origin)));
        got = (status, S3Fidelity.XmlCodeMessage(raw));
        Ensure(got == (403, ("SignatureDoesNotMatch", Mismatch)), $"presigned GET with a changed signature answered ({status}, {S3Fidelity.Repr(got.Item2)[1..]}");
        (status, _, raw) = await S3Fidelity.Send(ctx, "GET", getUrl, With(Browser, ("Origin", Origin)));
        Ensure(status == 200 && raw.AsSpan().SequenceEqual(body2), $"the unchanged GET URL then answered {status}: {Py.Repr(raw)}");
    }

    private static Dictionary<string, string> With(Dictionary<string, string> headers, params (string Name, string Value)[] extra)
    {
        var all = new Dictionary<string, string>(headers, StringComparer.Ordinal);
        foreach (var (name, value) in extra)
        {
            all[name] = value;
        }

        return all;
    }

    private static string Md5(byte[] body) => $"\"{Convert.ToHexStringLower(MD5.HashData(body))}\"";

    /// <summary><c>_cors_headers(headers)</c>.</summary>
    private static SortedDictionary<string, string> Cors(Dictionary<string, string> headers) =>
        new(headers.Where(h => h.Key.StartsWith("access-control-", StringComparison.Ordinal)).ToDictionary(), StringComparer.Ordinal);

    /// <summary><c>_tamper(url)</c>: the URL with the last hex digit of X-Amz-Signature changed.</summary>
    private static string Tamper(string url)
    {
        const string marker = "X-Amz-Signature=";
        var at = url.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var end = url.IndexOf('&', at);
        end = end < 0 ? url.Length : end;
        var last = url[end - 1];
        return url[..(end - 1)] + (last != '0' ? "0" : "1") + url[end..];
    }
}
