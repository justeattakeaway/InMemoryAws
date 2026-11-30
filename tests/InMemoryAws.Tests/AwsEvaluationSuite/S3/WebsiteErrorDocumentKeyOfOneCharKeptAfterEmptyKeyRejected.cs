// Translated from behavioral/s3/check_website_error_document_key_of_one_char_kept_after_empty_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.website-error-document-key-of-one-char-kept-after-empty-key-rejected</summary>
/// <remarks>
/// The check turns boto3's parameter validation off so the empty key reaches S3; the .NET SDK
/// doesn't validate lengths, so the ordinary client sends it.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class WebsiteErrorDocumentKeyOfOneCharKeptAfterEmptyKeyRejected
{
    private const string Check = "website-error-document-key-of-one-char-kept-after-empty-key-rejected";
    private static readonly (string?, string?) BadKey = ("InvalidArgument", "The ErrorDocument Key is not well formed");

    /// <summary>
    /// A one-character ErrorDocument key is the shortest S3 stores; an empty one is refused
    /// and the website configuration already on the bucket is left exactly as it was.
    /// </summary>
    [Test]
    [DisplayName("s3.website-error-document-key-of-one-char-kept-after-empty-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-weberr-", Check);

        await PutWebsite(s3, bucket, Site("x"));
        var first = await Website(s3, bucket);
        Ensure(Py.Equal(first.GetValueOrDefault("ErrorDocument"), Dict(("Key", "x"))), $"a one-character ErrorDocument key read back as {Py.Repr(first.GetValueOrDefault("ErrorDocument"))}");
        Ensure(Py.Equal(first.GetValueOrDefault("IndexDocument"), Dict(("Suffix", "home.html"))), $"IndexDocument read back as {Py.Repr(first.GetValueOrDefault("IndexDocument"))}");

        var got = await ErrorPair(() => PutWebsite(s3, bucket, Site(string.Empty)), "the call was expected to be refused but returned {}");
        Ensure(got == BadKey, $"an empty ErrorDocument key gave {Repr(got)}, expected {Repr(BadKey)}");

        var after = await Website(s3, bucket);
        Ensure(Py.Equal(after.GetValueOrDefault("ErrorDocument"), Dict(("Key", "x"))), $"after the refused put the ErrorDocument is {Py.Repr(after.GetValueOrDefault("ErrorDocument"))}, not the stored 'x'");
        Ensure(Py.Equal(after.GetValueOrDefault("IndexDocument"), Dict(("Suffix", "home.html"))), $"after the refused put the IndexDocument is {Py.Repr(after.GetValueOrDefault("IndexDocument"))}");

        await PutWebsite(s3, bucket, Site("y"));
        var final = await Website(s3, bucket);
        Ensure(Py.Equal(final.GetValueOrDefault("ErrorDocument"), Dict(("Key", "y"))), $"a second one-character key read back as {Py.Repr(final.GetValueOrDefault("ErrorDocument"))}, expected 'y'");

        await s3.DeleteBucketWebsiteAsync(new DeleteBucketWebsiteRequest { BucketName = bucket });
        var gone = await WebsiteRefusal(ctx, bucket);
        var want = ("NoSuchWebsiteConfiguration", NoWebsiteConfigurationMessage);
        Ensure(gone == want, $"reading the deleted website configuration gave {Repr(gone)}, expected {Repr(want)}");
    }

    private static Dictionary<string, object?> Site(string errorKey) =>
        Dict(("IndexDocument", Dict(("Suffix", "home.html"))), ("ErrorDocument", Dict(("Key", errorKey))));
}
