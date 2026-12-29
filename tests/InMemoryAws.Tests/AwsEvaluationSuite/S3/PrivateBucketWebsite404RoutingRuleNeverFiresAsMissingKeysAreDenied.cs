// Translated from behavioral/s3/check_private_bucket_website_404_routing_rule_never_fires_as_missing_keys_are_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.private-bucket-website-404-routing-rule-never-fires-as-missing-keys-are-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class PrivateBucketWebsite404RoutingRuleNeverFiresAsMissingKeysAreDenied
{
    private const string Check = "private-bucket-website-404-routing-rule-never-fires-as-missing-keys-are-denied";

    /// <summary>
    /// Without anonymous ListBucket a missing key on a private site answers 403, so a rule on
    /// HttpErrorCodeReturnedEquals 404 never redirects it while the same rule on 403 does.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/how-to-page-redirect.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/CustomErrorDocSupport.html
    /// </summary>
    [Test]
    [DisplayName("s3.private-bucket-website-404-routing-rule-never-fires-as-missing-keys-are-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-webcode-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3BucketCompare.Put(s3, bucket, "index.html", "<p>home</p>"u8.ToArray(), r => r.ContentType = "text/html");
        await s3.PutBucketWebsiteAsync(new PutBucketWebsiteRequest
        {
            BucketName = bucket,
            WebsiteConfiguration = new WebsiteConfiguration
            {
                IndexDocumentSuffix = "index.html",
                RoutingRules =
                [
                    new RoutingRule
                    {
                        Condition = new RoutingRuleCondition { KeyPrefixEquals = "lost/", HttpErrorCodeReturnedEquals = "404" },
                        Redirect = new RoutingRuleRedirect { ReplaceKeyPrefixWith = "found/" },
                    },
                    new RoutingRule
                    {
                        Condition = new RoutingRuleCondition { KeyPrefixEquals = "members/", HttpErrorCodeReturnedEquals = "403" },
                        Redirect = new RoutingRuleRedirect { ReplaceKeyPrefixWith = "signin/" },
                    },
                ],
            },
        });
        var root = await S3Fidelity.WebsiteBaseUrl(ctx, bucket, dashFirst: true);

        // Control: the 403-conditioned rule proves rules are live and that the refusal is a 403.
        var (headers, _) = await S3PrivateWebsite.AwaitStatus(ctx, $"{root}/members/area.html", 301);
        var location = headers.GetValueOrDefault("location", string.Empty);
        Ensure(
            S3PrivateWebsite.UrlSplit(location).Path == "/signin/area.html",
            $"the 403 rule redirected to {Py.Repr(location)}, expected path /signin/area.html");

        (var status, headers, var body) = await S3PrivateWebsite.Fetch(ctx, $"{root}/lost/page.html");
        Ensure(
            !headers.TryGetValue("location", out var redirected),
            $"the 404 rule redirected a key the private site answers 403 for: {Py.Repr(redirected)}");
        var error = S3PrivateWebsite.PageError(body);
        Ensure(
            status == 403 && error == S3PrivateWebsite.Denied,
            $"GET /lost/page.html answered {status} {Py.Repr(error)}, expected 403 {Py.Repr(S3PrivateWebsite.Denied)}");
        var missing = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = "lost/" })).KeyCount;
        Ensure(missing == 0, $"the bucket holds {Py.Repr(missing)} key(s) under lost/, expected none");
    }
}
