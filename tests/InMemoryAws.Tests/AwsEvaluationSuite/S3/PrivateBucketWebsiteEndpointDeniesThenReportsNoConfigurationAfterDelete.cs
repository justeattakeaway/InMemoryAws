// Translated from behavioral/s3/check_private_bucket_website_endpoint_denies_then_reports_no_configuration_after_delete.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.private-bucket-website-endpoint-denies-then-reports-no-configuration-after-delete</summary>
[Category("AwsEvaluationSuite")]
public sealed class PrivateBucketWebsiteEndpointDeniesThenReportsNoConfigurationAfterDelete
{
    private const string Check = "private-bucket-website-endpoint-denies-then-reports-no-configuration-after-delete";
    private static readonly byte[] Page = "<!doctype html><title>landing</title><p>served only to signed readers</p>"u8.ToArray();
    private static readonly (string? Code, string? Message) NoSite = ("NoSuchWebsiteConfiguration", "The specified bucket does not have a website configuration");

    /// <summary>
    /// <c>_refusal_settled(ctx, lambda: s3.get_bucket_website(Bucket=bucket))</c>: repeats the read until it is
    /// refused, as bucket configuration deletes settle eventually.
    /// </summary>
    private static async Task<(string? Code, string? Message)> WebsiteRefusalSettled(FidelityContext ctx, string bucket)
    {
        var cap = S3PrivateWebsite.Cap(ctx, 60.0);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            // The .NET SDK answers GetBucketWebsite's 404 as an empty success.
            var (status, code, message) = await S3Fidelity.Raw(ctx, "GET", $"{bucket}?website");
            if (status >= 300)
            {
                return (code, message);
            }

            Ensure(clock.Elapsed.TotalSeconds <= cap, $"the read still succeeded {cap:F0}s after the delete");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// A private bucket's website endpoint answers 403 AccessDenied while hosting is configured, and
    /// 404 NoSuchWebsiteConfiguration once DeleteBucketWebsite removes it; signed reads keep working.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/CustomErrorDocSupport.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteBucketWebsite.html
    /// </summary>
    [Test]
    [DisplayName("s3.private-bucket-website-endpoint-denies-then-reports-no-configuration-after-delete")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-webpriv-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3BucketCompare.Put(s3, bucket, "index.html", Page, r => r.ContentType = "text/html");
        var signed = await S3Fidelity.GetBytes(s3, bucket, "index.html");
        Ensure(signed.SequenceEqual(Page), $"a signed GetObject returned {S3Fidelity.Head(signed, 80)}, not the stored page");

        await S3Fidelity.PutWebsite(s3, bucket, S3Fidelity.IndexOnlyWebsite());
        var root = await S3Fidelity.WebsiteBaseUrl(ctx, bucket, dashFirst: true);

        // Hosting is on but nothing grants anonymous read: the endpoint refuses rather than serving.
        var (_, body) = await S3PrivateWebsite.AwaitStatus(ctx, $"{root}/", 403);
        var error = S3PrivateWebsite.PageError(body);
        Ensure(error == S3PrivateWebsite.Denied, $"the configured private site's 403 page named {Py.Repr(error)}");
        Ensure(!S3PrivateWebsite.Contains(body, Page), $"the 403 page leaked the private object's bytes: {S3Fidelity.Head(body)}");
        (var status, _, body) = await S3PrivateWebsite.Fetch(ctx, $"{root}/index.html");
        error = S3PrivateWebsite.PageError(body);
        Ensure(status == 403 && error == S3PrivateWebsite.Denied, $"GET /index.html on the private site answered {status} {Py.Repr(error)}");
        Ensure(!S3PrivateWebsite.Contains(body, Page), $"the private object was served anonymously: {S3Fidelity.Head(body)}");

        await s3.DeleteBucketWebsiteAsync(new DeleteBucketWebsiteRequest { BucketName = bucket });
        var got = await WebsiteRefusalSettled(ctx, bucket);
        Ensure(got == NoSite, $"GetBucketWebsite after the delete answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(NoSite)}");

        (_, body) = await S3PrivateWebsite.AwaitStatus(ctx, $"{root}/", 404);
        error = S3PrivateWebsite.PageError(body);
        Ensure(error == NoSite, $"the deleted site's 404 page named {Py.Repr(error)}");
        Ensure(!S3PrivateWebsite.Contains(body, Page), $"the 404 page carried the object's bytes: {S3Fidelity.Head(body)}");

        var kept = await S3Fidelity.GetBytes(s3, bucket, "index.html");
        Ensure(kept.SequenceEqual(Page), $"after the website delete a signed read returned {S3Fidelity.Head(kept, 80)}");
    }
}
