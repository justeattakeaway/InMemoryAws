using System.Text;
using System.Text.RegularExpressions;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the checks of a private bucket's website endpoint share.</summary>
public static class S3PrivateWebsite
{
    /// <summary>What the endpoint's 403 page names for a key nothing grants anonymously.</summary>
    public static readonly (string? Code, string? Message) Denied = ("AccessDenied", "Access Denied");

    /// <summary><c>_fetch(ctx, url)</c>: an anonymous GET, no redirect followed.</summary>
    public static Task<(int Status, Dictionary<string, string> Headers, byte[] Body)> Fetch(FidelityContext ctx, string url) =>
        S3Fidelity.Http(ctx, "GET", url);

    /// <summary>
    /// <c>_await_status(ctx, url, want)</c>: polls an anonymous GET of <paramref name="url"/> until it
    /// answers <paramref name="want"/>; fails with the last answer.
    /// </summary>
    public static async Task<(Dictionary<string, string> Headers, byte[] Body)> AwaitStatus(FidelityContext ctx, string url, int want, double capSeconds = 180.0)
    {
        var cap = Cap(ctx, capSeconds);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var (status, headers, body) = await Fetch(ctx, url);
            if (status == want)
            {
                return (headers, body);
            }

            if (clock.Elapsed.TotalSeconds > cap)
            {
                throw Fail($"{url} still answered {status} {Py.Repr(PageError(body))} after {cap:F0}s, expected {want}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary><c>max(5.0, min(cap_s, ctx.time_left() - 60.0))</c>: how long these checks poll.</summary>
    public static double Cap(FidelityContext ctx, double capSeconds)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Math.Max(5.0, Math.Min(capSeconds, ctx.TimeLeftSeconds - 60.0));
    }

    /// <summary>
    /// <c>_page_error(body)</c>: the (Code, Message) named on a website endpoint's HTML error page; null
    /// where it names none.
    /// </summary>
    public static (string? Code, string? Message) PageError(byte[] body)
    {
        var text = Encoding.UTF8.GetString(body);
        return (Group(text, "Code: ([A-Za-z]+)<"), Group(text, "Message: ([^<]*)<"));
    }

    /// <summary><c>urllib.parse.urlsplit(url)</c>'s <c>netloc</c> and <c>path</c>.</summary>
    public static (string NetLoc, string Path) UrlSplit(string url)
    {
        var parts = Regex.Match(url, "^(?:[a-z]+:)?(?://([^/?#]*))?([^?#]*)", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        return (parts.Groups[1].Value, parts.Groups[2].Value);
    }

    /// <summary><c>needle in body</c>.</summary>
    public static bool Contains(byte[] body, byte[] needle) => body.AsSpan().IndexOf(needle) >= 0;

    private static string? Group(string text, string pattern)
    {
        var match = Regex.Match(text, pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
        return match.Success ? match.Groups[1].Value : null;
    }
}
