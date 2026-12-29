using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the platform endpoint checks share: a BAIDU application with placeholder credentials, a channel
/// id, an endpoint, reading until a value settles, and the event notifications an application's topic delivers.
/// </summary>
public static class SnsPlatformEndpointChecks
{
    /// <summary><c>_SETTLE_S</c>: how long late event notifications are waited for.</summary>
    private const double SettleS = 30.0;

    /// <summary>A numeric Baidu channel id derived from a run-unique name.</summary>
    public static string BaiduChannel(string seed) =>
        BigInteger.Parse("0" + Sha256Hex(seed), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            .ToString(CultureInfo.InvariantCulture)[..18];

    /// <summary>A BAIDU platform application with placeholder credentials, deleted at the end.</summary>
    public static async Task<string> BaiduApplication(
        FidelityContext ctx, string prefix, Dictionary<string, string>? attributes = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sns = ctx.Sns;
        var arn = (await sns.CreatePlatformApplicationAsync(new CreatePlatformApplicationRequest
        {
            Name = FidelityContext.UniqueName(prefix), Platform = "BAIDU",
            Attributes = new(attributes ?? [])
            {
                ["PlatformPrincipal"] = FidelityContext.UniqueName("principal-"),
                ["PlatformCredential"] = FidelityContext.UniqueName("credential-"),
            },
        })).PlatformApplicationArn;
        ctx.OnCleanup(Teardown(() => sns.DeletePlatformApplicationAsync(new DeletePlatformApplicationRequest { PlatformApplicationArn = arn }), "NotFound"));
        return arn;
    }

    /// <summary>CreatePlatformEndpoint for <paramref name="channel"/>, deleted at the end; returns the ARN.</summary>
    public static async Task<string> BaiduEndpoint(
        FidelityContext ctx, string appArn, string channel, string userId, string? customUserData = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var sns = ctx.Sns;
        var arn = (await sns.CreatePlatformEndpointAsync(EndpointRequest(appArn, channel, userId, customUserData))).EndpointArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteEndpointAsync(new DeleteEndpointRequest { EndpointArn = arn }), "NotFound"));
        return arn;
    }

    /// <summary>The CreatePlatformEndpoint request of <see cref="BaiduEndpoint"/>.</summary>
    public static CreatePlatformEndpointRequest EndpointRequest(string appArn, string channel, string userId, string? customUserData = null)
    {
        var request = new CreatePlatformEndpointRequest
        {
            PlatformApplicationArn = appArn, Token = channel, Attributes = new() { ["ChannelId"] = channel, ["UserId"] = userId },
        };
        if (customUserData is not null)
        {
            request.CustomUserData = customUserData;
        }

        return request;
    }

    /// <summary>The endpoint's attributes.</summary>
    public static async Task<Dictionary<string, string>> EndpointAttributes(FidelityContext ctx, string arn)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return (await ctx.Sns.GetEndpointAttributesAsync(new GetEndpointAttributesRequest { EndpointArn = arn })).Attributes ?? [];
    }

    /// <summary>
    /// <c>_poll</c>: read until <c>ok(value)</c>; fails with the last value once
    /// <c>max(5, min(90, time_left - 60))</c> seconds run out.
    /// </summary>
    public static async Task<T> ReadUntilOk<T>(FidelityContext ctx, Func<Task<T>> read, Func<T, bool> ok, string what)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(ok);
        var cap = SnsCheckSteps.Within(ctx, 5.0, 90.0, 60.0);
        var clock = FidelityTime.StartNew();
        var value = await read();
        while (!ok(value))
        {
            if (clock.Elapsed.TotalSeconds >= cap)
            {
                throw Fail($"{what}: not within {SnsCheckSteps.Seconds(cap)}s; last read {Py.Repr(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
            value = await read();
        }

        return value;
    }

    /// <summary><c>_gone</c>: (code, message) once reading the endpoint is refused; a delete may take a moment to be seen.</summary>
    public static async Task<(string? Code, string? Message)> EndpointGone(FidelityContext ctx, string arn)
    {
        var error = await ReadUntilOk(ctx, () => FidelityContext.CaptureError(() => EndpointAttributes(ctx, arn)),
            e => e is not null, "the deleted endpoint stops reading");
        return (error!.Code, error.Message);
    }

    /// <summary><c>json.loads(envelope.get("Message", "{}"))</c>.</summary>
    public static JsonObject EventOf(JsonObject envelope) => JsonNode.Parse(Get(envelope, "Message") ?? "{}")!.AsObject();

    /// <summary>
    /// <c>_collect</c>, then <c>_drain</c>: every notification envelope the queue yields until one names
    /// <paramref name="endpointArn"/>, and those that still arrive over a bounded settle window.
    /// </summary>
    public static async Task<List<JsonObject>> EventEnvelopes(FidelityContext ctx, string url, string endpointArn, string what)
    {
        var cap = SnsCheckSteps.Within(ctx, 5.0, 120.0, 60.0);
        var clock = FidelityTime.StartNew();
        var envelopes = new List<JsonObject>();
        while (!envelopes.Any(e => Get(EventOf(e), "EndpointArn") == endpointArn))
        {
            if (clock.Elapsed.TotalSeconds >= cap)
            {
                throw Fail($"{what}: not seen within {SnsCheckSteps.Seconds(cap)}s; got {ReprAll(envelopes)}");
            }

            envelopes.AddRange(await Envelopes(ctx, url, waitSeconds: 5));
        }

        var settle = FidelityTime.StartNew();
        while (settle.Elapsed.TotalSeconds < SettleS)
        {
            envelopes.AddRange(await Envelopes(ctx, url, waitSeconds: 5));
        }

        return envelopes;
    }

    /// <summary>A list of parsed JSON objects as Python prints it.</summary>
    public static string ReprAll(IEnumerable<JsonObject> objects) => "[" + string.Join(", ", objects.Select(ReprJson)) + "]";

    /// <summary><c>{k: event.get(k) for k in keys}</c>.</summary>
    public static Dictionary<string, object?> Pick(JsonObject source, params string[] keys) =>
        keys.ToDictionary(k => k, object? (k) => Get(source, k));
}
