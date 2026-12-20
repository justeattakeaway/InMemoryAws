// Translated from behavioral/s3/check_presigned_url_signed_for_host_only_refuses_unsigned_x_amz_headers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.presigned-url-signed-for-host-only-refuses-unsigned-x-amz-headers</summary>
[Category("AwsEvaluationSuite")]
public sealed class PresignedUrlSignedForHostOnlyRefusesUnsignedXAmzHeaders
{
    private const string Check = "presigned-url-signed-for-host-only-refuses-unsigned-x-amz-headers";
    private const string NotSigned = "There were headers present in the request which were not signed";
    private static readonly byte[] Payload = "invoice 4471, net 30\n"u8.ToArray();

    private static readonly (string Name, string Value)[] PutExtras =
    [
        ("x-amz-meta-note", "draft"),
        ("x-amz-storage-class", "STANDARD_IA"),
        ("x-amz-tagging", "a=b"),
        ("x-amz-sdk-checksum-algorithm", "CRC32"),
    ];

    /// <summary>
    /// A SigV4 presigned PutObject or GetObject URL that signs only host is refused 403 AccessDenied
    /// naming the one x-amz-* header sent outside the signature, stores nothing, and the identical
    /// URL without that header is admitted.
    /// </summary>
    [Test]
    [DisplayName("s3.presigned-url-signed-for-host-only-refuses-unsigned-x-amz-headers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-psh-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        string Presign(string method, string key)
        {
            var url = S3Fidelity.Presign(ctx, method, bucket, key, 900);
            var signed = S3Fidelity.SignedHeaderNames(url);
            Ensure(signed.SetEquals(["host"]), $"{method} URL signs {Py.Repr(signed.Order(StringComparer.Ordinal).ToList())}, expected only ['host']");
            return url;
        }

        const string controlKey = "inbox/control.txt";
        var (status, _, body) = await S3Fidelity.Send(ctx, "PUT", Presign("PUT", controlKey), null, Payload);
        Ensure(status == 200, $"control presigned PUT answered {status} {ReprFields(body)}");
        Ensure(await HeadStatus(s3, bucket, controlKey) == "200", "control object is not readable");
        var stored = new HashSet<string>(StringComparer.Ordinal) { controlKey };
        for (var i = 0; i < PutExtras.Length; i++)
        {
            var (name, value) = PutExtras[i];
            var key = $"inbox/extra-{i}.txt";
            var url = Presign("PUT", key);
            (status, _, body) = await S3Fidelity.Send(ctx, "PUT", url, new Dictionary<string, string> { [name] = value }, Payload);
            var got = (status, ErrorFields(body));
            Ensure(got == (403, ("AccessDenied", NotSigned, name)), $"presigned PUT with unsigned {name} answered ({status}, {ReprFields(body)[1..]}");
            var missing = await HeadStatus(s3, bucket, key);
            Ensure(missing == "404", $"refused PUT with {name} left {Py.Repr(key)}: HeadObject {Py.Repr(missing)}");
            (status, _, _) = await S3Fidelity.Send(ctx, "PUT", url, null, Payload);
            Ensure(status == 200, $"the same URL without {name} answered {status}");
            stored.Add(key);
        }

        var getUrl = Presign("GET", controlKey);
        (status, _, body) = await S3Fidelity.Send(ctx, "GET", getUrl, new Dictionary<string, string> { ["x-amz-meta-note"] = "draft" });
        Ensure(
            (status, ErrorFields(body)) == (403, ("AccessDenied", NotSigned, "x-amz-meta-note")),
            $"presigned GET with unsigned x-amz-meta-note answered ({status}, {ReprFields(body)[1..]}");
        (status, _, body) = await S3Fidelity.Send(ctx, "GET", getUrl);
        Ensure(status == 200 && body.AsSpan().SequenceEqual(Payload), $"presigned GET without extra headers answered {status} {Py.Repr(body.Take(60).ToArray())}");
        var keys = (await S3CoreFidelity.ListAllKeys(s3, bucket)).ToHashSet(StringComparer.Ordinal);
        Ensure(
            keys.SetEquals(stored),
            $"bucket lists {Py.Repr(keys.Order(StringComparer.Ordinal).ToList())}, expected {Py.Repr(stored.Order(StringComparer.Ordinal).ToList())}");
    }

    /// <summary><c>_error_fields(body)</c>: (Code, Message, HeadersNotSigned) of an S3 XML error body.</summary>
    private static (string?, string?, string?) ErrorFields(byte[] body)
    {
        var fields = S3Fidelity.XmlFields(body);
        return (fields?.GetValueOrDefault("Code"), fields?.GetValueOrDefault("Message"), fields?.GetValueOrDefault("HeadersNotSigned"));
    }

    private static string ReprFields(byte[] body)
    {
        var (code, message, headers) = ErrorFields(body);
        return $"({Py.Repr(code)}, {Py.Repr(message)}, {Py.Repr(headers)})";
    }

    /// <summary><c>_head_status</c>: "200", or the code HeadObject was refused with.</summary>
    private static async Task<string> HeadStatus(IAmazonS3 s3, string bucket, string key)
    {
        var error = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key));
        return error is null ? "200" : S3Fidelity.HeadError(error).Code;
    }
}
