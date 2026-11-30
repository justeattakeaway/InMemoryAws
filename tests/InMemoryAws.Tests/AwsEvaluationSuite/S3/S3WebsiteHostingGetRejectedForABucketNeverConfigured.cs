// Translated from behavioral/s3/check_s3_website_hosting_get_rejected_for_a_bucket_never_configured.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-get-rejected-for-a-bucket-never-configured</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingGetRejectedForABucketNeverConfigured
{
    private const string Check = "s3-website-hosting-get-rejected-for-a-bucket-never-configured";
    private static readonly byte[] Index = Encoding.UTF8.GetBytes("<!doctype html><title>site index</title><p>hello from the configured twin</p>");

    /// <summary>
    /// An HTTP GET at the website endpoint hostname of a bucket never configured for website
    /// hosting answers 404 NoSuchWebsiteConfiguration and never the bucket's object bytes; a twin
    /// bucket with hosting enabled serves 200 at the same path at the same moment.
    ///
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/WebsiteEndpoints.html
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-get-rejected-for-a-bucket-never-configured")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var plain = await AclBucket(ctx, "sim2real-scn-web-plain-", Check);
        var site = await AclBucket(ctx, "sim2real-scn-web-site-", Check);

        await PutIndex(s3, plain);
        // Only requests carrying this per-run secret as Referer may read the bucket's objects.
        var referer = TokenUrlSafe();
        var withReferer = new Dictionary<string, string> { ["Referer"] = referer };
        await GrantPublicRead(s3, plain, "PublicRead", [$"arn:aws:s3:::{plain}/*"], referer);
        await PutIndex(s3, site);
        await GrantPublicRead(s3, site, "PublicRead", [$"arn:aws:s3:::{site}/*"], referer);
        await PutWebsite(s3, site, IndexOnlyWebsite());

        var baseSite = await WebsiteBaseUrl(ctx, site, dashFirst: false, withReferer);
        var (_, _, body) = await AwaitStatus(ctx, () => S3Fidelity.Http(ctx, "GET", $"{baseSite}/", withReferer), want: 200);
        Ensure(
            body.SequenceEqual(Index),
            $"the twin bucket's website endpoint must serve the index document's exact bytes once hosting is enabled; got {Head(body)}");

        var basePlain = await WebsiteBaseUrl(ctx, plain, dashFirst: false, withReferer);
        var (status, _, plainBody) = await S3Fidelity.Http(ctx, "GET", $"{basePlain}/", withReferer);
        Ensure(status == 404, $"GET {basePlain}/ on a bucket never configured for website hosting returned {status}, expected 404");
        var fields = HtmlErrorFields(plainBody);
        Ensure(
            fields.GetValueOrDefault("Code") == "NoSuchWebsiteConfiguration",
            $"the website endpoint's 404 page does not name NoSuchWebsiteConfiguration: {Head(plainBody, 300)}");
        Ensure(fields.GetValueOrDefault("Message") == NoWebsiteConfigurationMessage, fields.GetValueOrDefault("Message") ?? "None");
        Ensure(
            plainBody.AsSpan().IndexOf(Index) < 0,
            "the website endpoint served the never-configured bucket's object bytes instead of refusing the request");
    }

    private static Task<PutObjectResponse> PutIndex(Amazon.S3.IAmazonS3 s3, string bucket) =>
        s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "index.html", InputStream = new MemoryStream(Index), ContentType = "text/html" });
}
