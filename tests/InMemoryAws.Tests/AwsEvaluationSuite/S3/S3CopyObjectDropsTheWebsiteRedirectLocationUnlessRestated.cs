// Translated from behavioral/s3/check_s3_copy_object_drops_the_website_redirect_location_unless_restated.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-copy-object-drops-the-website-redirect-location-unless-restated</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CopyObjectDropsTheWebsiteRedirectLocationUnlessRestated
{
    private const string Check = "s3-copy-object-drops-the-website-redirect-location-unless-restated";
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("<html><body>moved</body></html>");

    /// <summary>
    /// CopyObject with MetadataDirective COPY keeps an object's Content-Type and user metadata but
    /// not its website redirect location, which reaches the copy only when the request restates it.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-copy-object-drops-the-website-redirect-location-unless-restated")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-webcp-", Check, tagKey: "sim2real-check");
        var put = new PutObjectRequest
        {
            BucketName = bucket,
            Key = "old.html",
            InputStream = new MemoryStream(Body),
            ContentType = "text/html",
            WebsiteRedirectLocation = "/new.html",
        };
        put.Metadata["page"] = "legacy";
        await s3.PutObjectAsync(put);
        var source = await s3.GetObjectMetadataAsync(bucket, "old.html");
        Ensure(source.WebsiteRedirectLocation == "/new.html", $"the source must carry its redirect location; got {Py.Repr(source.WebsiteRedirectLocation)}");

        await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = "old.html",
            DestinationBucket = bucket,
            DestinationKey = "copied.html",
            MetadataDirective = S3MetadataDirective.COPY,
        });
        var copied = await s3.GetObjectMetadataAsync(bucket, "copied.html");
        var kept = (copied.Headers.ContentType, MetadataOf(copied));
        Ensure(
            kept.ContentType == "text/html" && Py.Equal(kept.Item2, Dict(("page", "legacy"))),
            $"a COPY-directive copy must keep Content-Type and user metadata; got ({Py.Repr(kept.ContentType)}, {Py.Repr(kept.Item2)})");
        Ensure(
            copied.WebsiteRedirectLocation is null,
            $"the redirect location is not copied by the metadata directive; the copy reports {Py.Repr(copied.WebsiteRedirectLocation)}");

        await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = "old.html",
            DestinationBucket = bucket,
            DestinationKey = "restated.html",
            MetadataDirective = S3MetadataDirective.COPY,
            WebsiteRedirectLocation = "/new.html",
        });
        var restated = await s3.GetObjectMetadataAsync(bucket, "restated.html");
        Ensure(
            restated.WebsiteRedirectLocation == "/new.html",
            $"a copy that restates the redirect location must carry it; got {Py.Repr(restated.WebsiteRedirectLocation)}");
        var body = await GetBytes(s3, bucket, "copied.html");
        Ensure(body.SequenceEqual(Body), $"the copy must hold the source bytes; got {Head(body)}");
    }

    /// <summary>HeadObject's <c>Metadata</c> as boto3 gives it: names without their <c>x-amz-meta-</c> prefix.</summary>
    internal static Dictionary<string, object?> MetadataOf(GetObjectMetadataResponse head) =>
        head.Metadata.Keys.ToDictionary(k => k.Replace("x-amz-meta-", string.Empty, StringComparison.Ordinal), k => (object?)head.Metadata[k]);
}
