using System.Text.Json.Nodes;
using System.Xml.Linq;
using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the server access logging ports share: the log delivery grant on a destination's policy,
/// logging configurations written as boto3's dicts, and <c>LoggingEnabled</c> read back as boto3
/// parses it (the checks compare whole dicts, <c>{"SimplePrefix": {}}</c> included).
/// </summary>
public static partial class S3Fidelity
{
    private static readonly XNamespace XmlSchemaInstance = "http://www.w3.org/2001/XMLSchema-instance";

    /// <summary>
    /// <c>_grant_log_delivery</c>: a policy on <paramref name="destination"/> letting the logging service
    /// principal put objects under <paramref name="resourceSuffix"/> for <paramref name="source"/> alone.
    /// </summary>
    public static Task AllowLogDelivery(FidelityContext ctx, string destination, string source, string resourceSuffix, string? sid = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var statement = new JsonObject();
        if (sid is not null)
        {
            statement["Sid"] = sid;
        }

        statement["Effect"] = "Allow";
        statement["Principal"] = new JsonObject { ["Service"] = "logging.s3.amazonaws.com" };
        statement["Action"] = "s3:PutObject";
        statement["Resource"] = $"arn:aws:s3:::{destination}/{resourceSuffix}";
        statement["Condition"] = new JsonObject
        {
            ["ArnLike"] = new JsonObject { ["aws:SourceArn"] = $"arn:aws:s3:::{source}" },
            ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = ctx.Account },
        };
        var policy = new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(statement) };
        return ctx.S3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = destination, Policy = policy.ToJsonString() });
    }

    /// <summary>
    /// <c>s3.put_bucket_logging(Bucket=bucket, BucketLoggingStatus={"LoggingEnabled": enabled})</c>, or
    /// <c>BucketLoggingStatus={}</c> (logging off) when <paramref name="enabled"/> is null.
    /// </summary>
    public static Task PutLogging(IAmazonS3 s3, string bucket, Dictionary<string, object?>? enabled)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutBucketLoggingAsync(new PutBucketLoggingRequest
        {
            BucketName = bucket,
            LoggingConfig = enabled is null ? new S3BucketLoggingConfig() : LoggingConfigOf(enabled),
        });
    }

    /// <summary>
    /// <c>s3.get_bucket_logging(Bucket=bucket).get("LoggingEnabled")</c>, as boto3 parses it; null when
    /// logging is off. Read off the wire (signed, as boto3 sends it), since the SDK's model can't tell
    /// an empty <c>SimplePrefix</c> or grant list from an absent one.
    /// </summary>
    public static async Task<Dictionary<string, object?>?> LoggingEnabled(FidelityContext ctx, string bucket)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var host = $"s3.{ctx.Region}.amazonaws.com";
        var path = $"/{bucket}";
        var headers = SignHeaders(ctx.Region, "GET", host, path, [], FidelityTime.UtcNow.UtcDateTime, canonicalQuery: "logging=");
        var (status, _, body) = await Send(ctx, "GET", $"https://{host}{path}?logging", headers);
        var text = System.Text.Encoding.UTF8.GetString(body);
        if (status >= 300)
        {
            throw FidelityAssert.Fail($"GetBucketLogging on {bucket} answered {status}: {Py.Repr(text)}");
        }

        var root = XElement.Parse(text);

        return root.Elements().FirstOrDefault(e => e.Name.LocalName == "LoggingEnabled") is { } enabled
            ? (Dictionary<string, object?>)BotoLogging(enabled)
            : null;
    }

    /// <summary>
    /// The checks' <c>_settled</c> and <c>_read_until</c>: <see cref="LoggingEnabled"/>, polled every 2 s
    /// until it equals <paramref name="expected"/>, for max(10, min(60, time left - 30)) seconds;
    /// answers the last read either way.
    /// </summary>
    public static async Task<Dictionary<string, object?>?> SettledLogging(FidelityContext ctx, string bucket, Dictionary<string, object?>? expected)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var budget = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var current = await LoggingEnabled(ctx, bucket);
            if (Py.Equal(current, expected) || clock.Elapsed.TotalSeconds > budget)
            {
                return current;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>A boto3 <c>LoggingEnabled</c> dict as the SDK's <see cref="S3BucketLoggingConfig"/>.</summary>
    public static S3BucketLoggingConfig LoggingConfigOf(Dictionary<string, object?> enabled)
    {
        ArgumentNullException.ThrowIfNull(enabled);
        var config = new S3BucketLoggingConfig
        {
            TargetBucketName = (string?)enabled.GetValueOrDefault("TargetBucket"),
            TargetPrefix = (string?)enabled.GetValueOrDefault("TargetPrefix"),
        };
        if (enabled.GetValueOrDefault("TargetGrants") is IEnumerable<object?> grants)
        {
            config.Grants = [.. grants.Cast<Dictionary<string, object?>>().Select(GrantOf)];
        }

        if (enabled.GetValueOrDefault("TargetObjectKeyFormat") is Dictionary<string, object?> format)
        {
            config.TargetObjectKeyFormat = new TargetObjectKeyFormat();
            if (format.ContainsKey("SimplePrefix"))
            {
                config.TargetObjectKeyFormat.SimplePrefix = new SimplePrefix();
            }

            if (format.GetValueOrDefault("PartitionedPrefix") is Dictionary<string, object?> partitioned)
            {
                config.TargetObjectKeyFormat.PartitionedPrefix = new PartitionedPrefix
                {
                    PartitionDateSource = (string?)partitioned.GetValueOrDefault("PartitionDateSource"),
                };
            }
        }

        return config;
    }

    private static S3Grant GrantOf(Dictionary<string, object?> grant)
    {
        var grantee = (Dictionary<string, object?>)grant["Grantee"]!;
        var sdkGrantee = new S3Grantee();
        if (grantee.GetValueOrDefault("ID") is string id)
        {
            sdkGrantee.CanonicalUser = id;
        }

        if (grantee.GetValueOrDefault("URI") is string uri)
        {
            sdkGrantee.URI = uri;
        }

        return new S3Grant { Grantee = sdkGrantee, Permission = new S3Permission((string)grant["Permission"]!) };
    }

    /// <summary>
    /// An element of GetBucketLogging's answer as boto3 parses it: <c>TargetGrants</c> a list, an
    /// <c>xsi:type</c> attribute the member <c>Type</c>, the key format's members (even empty) dicts,
    /// and any other leaf its text.
    /// </summary>
    private static object BotoLogging(XElement element)
    {
        var name = element.Name.LocalName;
        if (name == "TargetGrants")
        {
            return element.Elements().Select(BotoLogging).Cast<object?>().ToList();
        }

        var type = element.Attribute(XmlSchemaInstance + "type");
        if (!element.HasElements && type is null && name is not ("SimplePrefix" or "PartitionedPrefix" or "TargetObjectKeyFormat"))
        {
            return element.Value;
        }

        var members = new Dictionary<string, object?>();
        foreach (var child in element.Elements())
        {
            members[child.Name.LocalName] = BotoLogging(child);
        }

        if (type is not null)
        {
            members["Type"] = type.Value;
        }

        return members;
    }
}
