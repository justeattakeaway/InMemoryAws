// Translated from behavioral/s3/check_get_object_language_and_encoding_overrides_leave_stored_metadata.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-object-language-and-encoding-overrides-leave-stored-metadata</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetObjectLanguageAndEncodingOverridesLeaveStoredMetadata
{
    private const string Check = "get-object-language-and-encoding-overrides-leave-stored-metadata";
    private static readonly byte[] Text = "Guten Tag, response headers can be rewritten per request.\n"u8.ToArray();

    /// <summary>
    /// GetObject's response-content-language and response-content-encoding rewrite only that
    /// response's headers; the object's stored metadata and bytes stay as they were written.
    /// </summary>
    [Test]
    [DisplayName("s3.get-object-language-and-encoding-overrides-leave-stored-metadata")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-respover-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var put = new PutObjectRequest { BucketName = bucket, Key = "greeting.txt", InputStream = new MemoryStream(Text), ContentType = "text/plain" };
        put.Headers.ContentLanguage = "en";
        await s3.PutObjectAsync(put);

        using (var plain = await s3.GetObjectAsync(bucket, "greeting.txt"))
        {
            Ensure(plain.Headers.ContentLanguage == "en", $"an unmodified read reports Content-Language {Py.Repr(plain.Headers.ContentLanguage)}, expected 'en'");
            Ensure(
                string.IsNullOrEmpty(plain.Headers.ContentEncoding),
                $"an object stored without an encoding reads back Content-Encoding {Py.Repr(plain.Headers.ContentEncoding)}");
            await S3Fidelity.ReadBody(plain);
        }

        using (var rewritten = await s3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = bucket,
            Key = "greeting.txt",
            ResponseHeaderOverrides = new ResponseHeaderOverrides { ContentLanguage = "de-DE", ContentEncoding = "identity" },
        }))
        {
            var got = (rewritten.Headers.ContentLanguage, rewritten.Headers.ContentEncoding, rewritten.Headers.ContentType);
            Ensure(
                got == ("de-DE", "identity", "text/plain"),
                $"the overriding read answered (language, encoding, type) ({Py.Repr(got.Item1)}, {Py.Repr(got.Item2)}, {Py.Repr(got.Item3)}), expected ('de-DE', 'identity', 'text/plain')");
            var served = await S3Fidelity.ReadBody(rewritten);
            Ensure(served.SequenceEqual(Text), $"the overriding read served {Py.Repr(served)}, expected the stored bytes");
        }

        var stored = await s3.GetObjectMetadataAsync(bucket, "greeting.txt");
        var encoding = string.IsNullOrEmpty(stored.Headers.ContentEncoding) ? null : stored.Headers.ContentEncoding;
        Ensure(
            (stored.Headers.ContentLanguage, encoding, stored.ContentLength) == ("en", null, Text.Length),
            $"after an overriding read the object's own metadata is ({Py.Repr(stored.Headers.ContentLanguage)}, {Py.Repr(encoding)}, {stored.ContentLength}), expected ('en', None, {Text.Length})");
    }
}
