using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the website configuration ports (<c>s3-website-hosting-*</c>) share: their website documents
/// as boto3 writes and reads them (dicts whose present keys are part of the claim), and the
/// configuration through the SDK.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>The message of GetBucketWebsite's <c>NoSuchWebsiteConfiguration</c>.</summary>
    public const string NoWebsiteConfigurationMessage = "The specified bucket does not have a website configuration";

    /// <summary>
    /// <c>s3.put_bucket_website(Bucket=bucket, WebsiteConfiguration=document)</c>, with
    /// <paramref name="document"/> shaped as boto3 takes it (see <see cref="WebsiteConfigurationOf"/>).
    /// </summary>
    public static Task PutWebsite(IAmazonS3 s3, string bucket, Dictionary<string, object?> document)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutBucketWebsiteAsync(new PutBucketWebsiteRequest { BucketName = bucket, WebsiteConfiguration = WebsiteConfigurationOf(document) });
    }

    /// <summary>
    /// <c>_website(s3, bucket)</c>: GetBucketWebsite's body minus <c>ResponseMetadata</c>, as boto3 parses
    /// it: a member is present only when S3 answered it.
    /// </summary>
    public static async Task<Dictionary<string, object?>> Website(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var response = await s3.GetBucketWebsiteAsync(new GetBucketWebsiteRequest { BucketName = bucket });
        return WebsiteDocumentOf(response.WebsiteConfiguration);
    }

    /// <summary>
    /// <c>_error(lambda: s3.get_bucket_website(Bucket=bucket))</c>. The .NET SDK answers GetBucketWebsite's
    /// 404 as an empty success, so the refusal is read off the wire; a success fails the check.
    /// </summary>
    public static async Task<(string? Code, string? Message)> WebsiteRefusal(FidelityContext ctx, string bucket)
    {
        var error = await RawError(ctx, "GET", $"{bucket}?website", "the call succeeded; real AWS rejects it, so there is no error to read");
        return (error.Code, error.Message);
    }

    /// <summary>
    /// <c>_website_or_none(s3, bucket)</c>: the bucket's website document, or null when GetBucketWebsite
    /// answers <c>NoSuchWebsiteConfiguration</c>; any other refusal fails the walk. The .NET SDK answers
    /// that 404 as an empty success, so the status is read off the wire first.
    /// </summary>
    public static async Task<Dictionary<string, object?>?> WebsiteOrNone(FidelityContext ctx, string bucket)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var (status, code, message) = await Raw(ctx, "GET", $"{bucket}?website");
        if (status < 300)
        {
            return await Website(ctx.S3, bucket);
        }

        return code == "NoSuchWebsiteConfiguration"
            ? null
            : throw FidelityAssert.Fail($"GetBucketWebsite on {bucket} answered {status} {Py.Repr(code)} {Py.Repr(message)}");
    }

    /// <summary>A boto3 website document as the SDK's <see cref="WebsiteConfiguration"/>.</summary>
    public static WebsiteConfiguration WebsiteConfigurationOf(Dictionary<string, object?> document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var configuration = new WebsiteConfiguration();
        if (document.GetValueOrDefault("IndexDocument") is Dictionary<string, object?> index)
        {
            configuration.IndexDocumentSuffix = (string?)index.GetValueOrDefault("Suffix");
        }

        if (document.GetValueOrDefault("ErrorDocument") is Dictionary<string, object?> error)
        {
            configuration.ErrorDocument = (string?)error.GetValueOrDefault("Key");
        }

        if (document.GetValueOrDefault("RedirectAllRequestsTo") is Dictionary<string, object?> redirectAll)
        {
            configuration.RedirectAllRequestsTo = RedirectOf(redirectAll);
        }

        if (document.GetValueOrDefault("RoutingRules") is IEnumerable<object?> rules)
        {
            configuration.RoutingRules = [.. rules.Cast<Dictionary<string, object?>>().Select(RoutingRuleOf)];
        }

        return configuration;
    }

    /// <summary>The SDK's <see cref="WebsiteConfiguration"/> as boto3's dict: only the members S3 answered.</summary>
    public static Dictionary<string, object?> WebsiteDocumentOf(WebsiteConfiguration? configuration)
    {
        var document = new Dictionary<string, object?>();
        if (configuration is null)
        {
            return document;
        }

        if (configuration.RedirectAllRequestsTo is { } redirectAll)
        {
            document["RedirectAllRequestsTo"] = RedirectDocument(redirectAll);
        }

        if (configuration.IndexDocumentSuffix is { } suffix)
        {
            document["IndexDocument"] = Dict(("Suffix", suffix));
        }

        if (configuration.ErrorDocument is { } key)
        {
            document["ErrorDocument"] = Dict(("Key", key));
        }

        if (configuration.RoutingRules is { } rules)
        {
            document["RoutingRules"] = rules.Select(RoutingRuleDocument).Cast<object?>().ToList();
        }

        return document;
    }

    /// <summary><c>{"IndexDocument": {"Suffix": "index.html"}}</c>, the checks' positive control.</summary>
    public static Dictionary<string, object?> IndexOnlyWebsite() => Dict(("IndexDocument", Dict(("Suffix", "index.html"))));

    /// <summary>
    /// The rejection checks' positive control: an index-only configuration on the same bucket is
    /// accepted and reads back exactly; answers it, for <see cref="EnsureWebsiteUnchanged"/>.
    /// </summary>
    public static async Task<Dictionary<string, object?>> WebsiteControl(IAmazonS3 s3, string bucket)
    {
        await PutWebsite(s3, bucket, IndexOnlyWebsite());
        var before = await Website(s3, bucket);
        FidelityAssert.Ensure(
            Py.Equal(before, IndexOnlyWebsite()),
            $"the positive control's index-only configuration must read back exactly; got {Py.Repr(before)}");
        return before;
    }

    /// <summary>The rejection checks' last step: the refused put left the stored configuration untouched.</summary>
    public static async Task EnsureWebsiteUnchanged(IAmazonS3 s3, string bucket, Dictionary<string, object?> before)
    {
        var after = await Website(s3, bucket);
        FidelityAssert.Ensure(
            Py.Equal(after, before),
            $"the refused put must leave the stored configuration untouched; before {Py.Repr(before)}, after {Py.Repr(after)}");
    }

    /// <summary><c>exc.response["Error"]</c> of a refusal, as the checks print it.</summary>
    public static string ErrorDictRepr((string? Code, string? Message) error) =>
        Py.Repr(Dict(("Code", error.Code), ("Message", error.Message)));

    /// <summary>The routing rules <paramref name="count"/> of the checks write: <c>old{i:02d}/</c> redirected to <c>new{i:02d}/</c>.</summary>
    public static List<object?> PrefixRoutingRules(int count) =>
        [.. Enumerable.Range(0, count).Select(i => (object?)Dict(
            ("Condition", Dict(("KeyPrefixEquals", $"old{i:00}/"))),
            ("Redirect", Dict(("ReplaceKeyPrefixWith", $"new{i:00}/")))))];

    private static RoutingRule RoutingRuleOf(Dictionary<string, object?> rule)
    {
        var routing = new RoutingRule();
        if (rule.GetValueOrDefault("Condition") is Dictionary<string, object?> condition)
        {
            routing.Condition = new RoutingRuleCondition
            {
                KeyPrefixEquals = (string?)condition.GetValueOrDefault("KeyPrefixEquals"),
                HttpErrorCodeReturnedEquals = (string?)condition.GetValueOrDefault("HttpErrorCodeReturnedEquals"),
            };
        }

        if (rule.GetValueOrDefault("Redirect") is Dictionary<string, object?> redirect)
        {
            routing.Redirect = RedirectOf(redirect);
        }

        return routing;
    }

    private static RoutingRuleRedirect RedirectOf(Dictionary<string, object?> redirect) => new()
    {
        HostName = (string?)redirect.GetValueOrDefault("HostName"),
        HttpRedirectCode = (string?)redirect.GetValueOrDefault("HttpRedirectCode"),
        Protocol = (string?)redirect.GetValueOrDefault("Protocol"),
        ReplaceKeyPrefixWith = (string?)redirect.GetValueOrDefault("ReplaceKeyPrefixWith"),
        ReplaceKeyWith = (string?)redirect.GetValueOrDefault("ReplaceKeyWith"),
    };

    private static Dictionary<string, object?> RoutingRuleDocument(RoutingRule rule)
    {
        var document = new Dictionary<string, object?>();
        if (rule.Condition is { } condition)
        {
            var members = new Dictionary<string, object?>();
            if (condition.HttpErrorCodeReturnedEquals is { } code)
            {
                members["HttpErrorCodeReturnedEquals"] = code;
            }

            if (condition.KeyPrefixEquals is { } prefix)
            {
                members["KeyPrefixEquals"] = prefix;
            }

            document["Condition"] = members;
        }

        if (rule.Redirect is { } redirect)
        {
            document["Redirect"] = RedirectDocument(redirect);
        }

        return document;
    }

    private static Dictionary<string, object?> RedirectDocument(RoutingRuleRedirect redirect)
    {
        var document = new Dictionary<string, object?>();
        foreach (var (name, value) in new[]
        {
            ("HostName", redirect.HostName),
            ("HttpRedirectCode", redirect.HttpRedirectCode),
            ("Protocol", redirect.Protocol),
            ("ReplaceKeyPrefixWith", redirect.ReplaceKeyPrefixWith),
            ("ReplaceKeyWith", redirect.ReplaceKeyWith),
        })
        {
            if (value is not null)
            {
                document[name] = value;
            }
        }

        return document;
    }
}
