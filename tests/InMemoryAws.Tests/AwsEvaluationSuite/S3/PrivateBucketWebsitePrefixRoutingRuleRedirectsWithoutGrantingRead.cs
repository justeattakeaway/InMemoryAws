// Translated from behavioral/s3/check_private_bucket_website_prefix_routing_rule_redirects_without_granting_read.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.private-bucket-website-prefix-routing-rule-redirects-without-granting-read</summary>
[Category("AwsEvaluationSuite")]
public sealed class PrivateBucketWebsitePrefixRoutingRuleRedirectsWithoutGrantingRead
{
    private const string Check = "private-bucket-website-prefix-routing-rule-redirects-without-granting-read";
    private static readonly byte[] Body = "<!doctype html><title>manual</title><p>moved section</p>"u8.ToArray();

    /// <summary>
    /// <c>_stored_rules</c>: the conditions of the bucket's stored routing rules, read until the new website
    /// configuration is visible.
    /// </summary>
    private static async Task<List<object?>> StoredConditions(FidelityContext ctx, string bucket)
    {
        var cap = S3PrivateWebsite.Cap(ctx, 60.0);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            if (await S3Fidelity.WebsiteOrNone(ctx, bucket) is { } website)
            {
                return [.. ((List<object?>)website["RoutingRules"]!).Select(r => ((Dictionary<string, object?>)r!)["Condition"])];
            }

            Ensure(clock.Elapsed.TotalSeconds <= cap, "GetBucketWebsite was refused with NoSuchWebsiteConfiguration");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// On a private bucket a routing rule conditioned only on KeyPrefixEquals answers 301 to the
    /// rewritten key on the same website host, while a key no rule matches is refused 403 AccessDenied.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/how-to-page-redirect.html
    /// </summary>
    [Test]
    [DisplayName("s3.private-bucket-website-prefix-routing-rule-redirects-without-granting-read")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-webrule-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        foreach (var key in new[] { "index.html", "guide/setup.html", "manual/setup.html" })
        {
            await S3BucketCompare.Put(s3, bucket, key, Body, r => r.ContentType = "text/html");
        }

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
                        Condition = new RoutingRuleCondition { KeyPrefixEquals = "guide/" },
                        Redirect = new RoutingRuleRedirect { ReplaceKeyPrefixWith = "manual/" },
                    },
                ],
            },
        });
        var stored = await StoredConditions(ctx, bucket);
        Ensure(
            Py.Equal(stored, new List<object?> { S3Fidelity.Dict(("KeyPrefixEquals", "guide/")) }),
            $"the stored routing rule conditions were {Py.Repr(stored)}");
        var root = await S3Fidelity.WebsiteBaseUrl(ctx, bucket, dashFirst: true);

        var (headers, body) = await S3PrivateWebsite.AwaitStatus(ctx, $"{root}/guide/setup.html", 301);
        var location = headers.GetValueOrDefault("location", string.Empty);
        var (netLoc, path) = S3PrivateWebsite.UrlSplit(location);
        Ensure(path == "/manual/setup.html", $"the prefix rule redirected to {Py.Repr(location)}, expected path /manual/setup.html");
        Ensure(netLoc == S3PrivateWebsite.UrlSplit(root).NetLoc, $"a rule naming no HostName redirected off the site host: {Py.Repr(location)}");
        Ensure(!S3PrivateWebsite.Contains(body, Body), $"the redirect carried the object's bytes: {S3Fidelity.Head(body)}");

        // A key outside the rule's prefix reaches object access, which nothing grants anonymously.
        (var status, _, body) = await S3PrivateWebsite.Fetch(ctx, $"{root}/manual/setup.html");
        var error = S3PrivateWebsite.PageError(body);
        Ensure(
            status == 403 && error == S3PrivateWebsite.Denied,
            $"GET /manual/setup.html answered {status} {Py.Repr(error)}, expected 403 {Py.Repr(S3PrivateWebsite.Denied)}");
        Ensure(!S3PrivateWebsite.Contains(body, Body), $"the private object was served anonymously: {S3Fidelity.Head(body)}");

        var signed = await S3Fidelity.GetBytes(s3, bucket, "manual/setup.html");
        Ensure(signed.SequenceEqual(Body), $"a signed read of the redirect target returned {S3Fidelity.Head(signed, 80)}");
    }
}
