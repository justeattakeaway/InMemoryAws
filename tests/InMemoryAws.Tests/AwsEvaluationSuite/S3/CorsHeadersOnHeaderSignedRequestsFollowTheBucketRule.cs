// Translated from behavioral/s3/check_cors_headers_on_header_signed_requests_follow_the_bucket_rule.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.cors-headers-on-header-signed-requests-follow-the-bucket-rule</summary>
/// <remarks>
/// The check's browser client adds <c>Origin</c> on botocore's <c>before-sign</c> event. The .NET SDK
/// keeps only the first value of a header HttpClient parses as a list, so <c>Vary</c> would read as
/// <c>Origin</c> alone; the browser client here is an SDK client whose requests go through
/// <see cref="BrowserHandler"/>, which adds the <c>Origin</c> and keeps each answer's whole
/// <c>Vary</c>. A <c>Vary</c> header's tokens are kept as a sorted list where the Python keeps a set.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class CorsHeadersOnHeaderSignedRequestsFollowTheBucketRule
{
    private const string Check = "cors-headers-on-header-signed-requests-follow-the-bucket-rule";
    private const string Origin = "https://app.sim2real-probe.example.com";
    private const string OtherOrigin = "https://elsewhere.sim2real-probe.example.com";

    /// <summary>
    /// Header-signed object, listing and multipart calls carrying Origin get no CORS headers before
    /// the bucket has a rule, the rule's exact grant once one matches, and none for another origin.
    /// </summary>
    [Test]
    [DisplayName("s3.cors-headers-on-header-signed-requests-follow-the-bucket-rule")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // A client of its own, so the Origin it adds to every request never reaches another check.
        var handler = new BrowserHandler(ctx.RawHttpClient(InMemoryAws.Http.AwsServiceType.S3)) { Origin = Origin };
        var browser = new AmazonS3Client(
            new Amazon.Runtime.BasicAWSCredentials("test", "test"),
            new AmazonS3Config
            {
                RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(ctx.Region),
                RetryMode = Amazon.Runtime.RequestRetryMode.Standard,
                MaxErrorRetry = 2,
                HttpClientFactory = new BrowserClientFactory(handler),
            });
        ctx.OnCleanup(() =>
        {
            browser.Dispose();
            handler.Dispose();
            return Task.CompletedTask;
        });
        var bucket = await AclBucket(ctx, "sim2real-behav-cors-", Check);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "app/index.txt", ContentBody = "index" });

        var calls = new (string Op, Func<Task<object>> Call)[]
        {
            ("GetObject", async () =>
            {
                using var response = await browser.GetObjectAsync(bucket, "app/index.txt");
                await ReadBody(response);
                return response;
            }),
            ("HeadObject", async () => await browser.GetObjectMetadataAsync(bucket, "app/index.txt")),
            ("PutObject", async () => await browser.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "app/upload.txt", ContentBody = "upload" })),
            ("ListObjectsV2", async () => await browser.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = "app/" })),
            ("GetObjectTagging", async () => await browser.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = "app/index.txt" })),
            ("CreateMultipartUpload", async () => await browser.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = "app/mpu.txt" })),
        };

        async Task<Dictionary<string, object?>> All()
        {
            var answers = new Dictionary<string, object?>();
            foreach (var (op, call) in calls)
            {
                answers[op] = await CorsHeaders(browser, handler, op, call);
            }

            return answers;
        }

        Dictionary<string, object?> Each(object? value) => calls.ToDictionary(c => c.Op, _ => value);

        var before = await All();
        Ensure(Py.Equal(before, Each(Dict())), $"CORS headers before any rule: {Py.Repr(before)}");

        await PutCorsRules(s3, bucket, new CORSRule
        {
            AllowedOrigins = [Origin],
            AllowedMethods = ["GET", "PUT", "HEAD", "POST"],
            AllowedHeaders = ["*"],
            ExposeHeaders = ["ETag"],
            MaxAgeSeconds = 600,
        });
        // A CORS rule takes effect after PutBucketCors returns, so poll every call until all of them
        // carry the grant. The number of calls the poll makes is never graded; only the answers are.
        var granted = Dict(
            ("access-control-allow-origin", Origin),
            ("access-control-allow-methods", "GET, PUT, HEAD, POST"),
            ("access-control-expose-headers", "ETag"),
            ("access-control-max-age", "600"),
            ("access-control-allow-credentials", "true"),
            ("vary", new List<string> { "Access-Control-Request-Headers", "Access-Control-Request-Method", "Origin" }));
        var want = Each(granted);
        var waitS = Math.Max(0.0, Math.Min(120.0, ctx.TimeLeftSeconds - 30));
        var clock = FidelityTime.StartNew();
        var delay = 1.0;
        Dictionary<string, object?> after;
        while (!Py.Equal(after = await All(), want))
        {
            if (clock.Elapsed.TotalSeconds > waitS)
            {
                throw Fail($"CORS headers under a matching rule after {waitS:F0} s: {Py.Repr(after)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }

        handler.Origin = OtherOrigin;
        var other = await All();
        Ensure(Py.Equal(other, Each(Dict())), $"CORS headers for an origin no rule allows: {Py.Repr(other)}");
    }

    /// <summary>
    /// <c>_cors_headers(op, call)</c>: the <c>Access-Control-*</c> response headers and <c>Vary</c> of the
    /// call; a refused call fails the check.
    /// </summary>
    private static async Task<Dictionary<string, object?>> CorsHeaders(AmazonS3Client browser, BrowserHandler handler, string op, Func<Task<object>> call)
    {
        Dictionary<string, string> headers;
        handler.LastVary = null;
        try
        {
            (_, headers) = await WithHeaders(browser, call);
        }
        catch (AmazonS3Exception ex)
        {
            throw Fail($"{op} with an Origin header was refused: {Py.Repr(ex.ErrorCode)} {Py.Repr(ex.Message)}");
        }

        var got = new Dictionary<string, object?>();
        foreach (var (name, value) in headers)
        {
            if (name.StartsWith("access-control-", StringComparison.Ordinal))
            {
                got[name] = value;
            }
        }

        if (handler.LastVary is { } vary)
        {
            // Vary names a set of request headers; its order is not part of the grant.
            got["vary"] = vary.Split(',').Select(t => t.Trim()).Distinct().Order(StringComparer.Ordinal).ToList();
        }

        return got;
    }

    /// <summary>Sends the browser client's requests with its <c>Origin</c>, and keeps the last answer's whole <c>Vary</c>.</summary>
    private sealed class BrowserHandler(HttpClient raw) : HttpMessageHandler
    {
        public string Origin { get; set; } = string.Empty;

        public string? LastVary { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // HttpClient sends a message once, so the SDK's request is copied for the cloud's client.
            using var copy = new HttpRequestMessage(request.Method, request.RequestUri);
            foreach (var header in request.Headers)
            {
                copy.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            copy.Headers.Remove("Origin");
            copy.Headers.TryAddWithoutValidation("Origin", Origin);
            if (request.Content is { } content)
            {
                copy.Content = new ByteArrayContent(await content.ReadAsByteArrayAsync(cancellationToken));
                foreach (var header in content.Headers)
                {
                    copy.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            var response = await raw.SendAsync(copy, cancellationToken);
            LastVary = response.Headers.TryGetValues("Vary", out var values) ? string.Join(", ", values) : null;
            return response;
        }
    }

    private sealed class BrowserClientFactory(BrowserHandler handler) : Amazon.Runtime.HttpClientFactory
    {
        public override HttpClient CreateHttpClient(Amazon.Runtime.IClientConfig clientConfig) => new(handler, disposeHandler: false);

        public override bool UseSDKHttpClientCaching(Amazon.Runtime.IClientConfig clientConfig) => false;

        public override bool DisposeHttpClientsAfterUse(Amazon.Runtime.IClientConfig clientConfig) => false;
    }
}
