// Translated from behavioral/s3/check_s3_self_copy_changing_only_the_website_redirect_location_is_accepted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-self-copy-changing-only-the-website-redirect-location-is-accepted</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3SelfCopyChangingOnlyTheWebsiteRedirectLocationIsAccepted
{
    private const string Check = "s3-self-copy-changing-only-the-website-redirect-location-is-accepted";
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("<html><body>landing</body></html>");
    private static readonly (string?, string?) SelfCopyRefused = (
        "InvalidRequest",
        "This copy request is illegal because it is trying to copy an object to itself without "
        + "changing the object's metadata, storage class, website redirect location or encryption "
        + "attributes.");

    /// <summary>
    /// A copy of an object onto itself that changes nothing is refused InvalidRequest, but one whose
    /// only change is the website redirect location is accepted and keeps the bytes and metadata.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-self-copy-changing-only-the-website-redirect-location-is-accepted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-webself-", Check, tagKey: "sim2real-check");
        var put = new PutObjectRequest { BucketName = bucket, Key = "index.html", InputStream = new MemoryStream(Body), ContentType = "text/html" };
        put.Metadata["page"] = "landing";
        await s3.PutObjectAsync(put);

        CopyObjectRequest SelfCopy() => new()
        {
            SourceBucket = bucket,
            SourceKey = "index.html",
            DestinationBucket = bucket,
            DestinationKey = "index.html",
            MetadataDirective = S3MetadataDirective.COPY,
        };

        var refused = await ErrorPair(() => s3.CopyObjectAsync(SelfCopy()), "the call succeeded where real AWS rejects it; it returned {}");
        Ensure(refused == SelfCopyRefused, $"an unchanged self-copy must be refused; got {Repr(refused)}");
        var unchanged = await s3.GetObjectMetadataAsync(bucket, "index.html");
        Ensure(
            unchanged.WebsiteRedirectLocation is null,
            $"the refused copy must not add a redirect; got {Py.Repr(unchanged.WebsiteRedirectLocation)}");

        var redirect = SelfCopy();
        redirect.WebsiteRedirectLocation = "/moved.html";
        await s3.CopyObjectAsync(redirect);
        var head = await s3.GetObjectMetadataAsync(bucket, "index.html");
        var metadata = S3CopyObjectDropsTheWebsiteRedirectLocationUnlessRestated.MetadataOf(head);
        Ensure(
            head.WebsiteRedirectLocation == "/moved.html" && head.Headers.ContentType == "text/html" && Py.Equal(metadata, Dict(("page", "landing"))),
            "the redirect-only self-copy must set the redirect and keep Content-Type and metadata; " +
            $"got ({Py.Repr(head.WebsiteRedirectLocation)}, {Py.Repr(head.Headers.ContentType)}, {Py.Repr(metadata)})");
        var body = await GetBytes(s3, bucket, "index.html");
        Ensure(body.SequenceEqual(Body), $"the self-copy must keep the object bytes; got {Head(body)}");
    }
}
