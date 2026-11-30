using System.Globalization;
using System.Xml.Linq;
using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the Object Lock default-retention ports share: a bucket's lock configuration as the dict
/// boto3 parses (<c>s3.get_object_lock_configuration(...)["ObjectLockConfiguration"]</c>), and the one
/// a check writes, for comparing the two with <see cref="Py.Equal"/>.
/// </summary>
public static class S3LockConfiguration
{
    /// <summary>
    /// <c>{"ObjectLockEnabled": "Enabled", "Rule": {"DefaultRetention": {"Mode": mode, "Days": days, "Years": years}}}</c>,
    /// the rule left out when <paramref name="mode"/> is null, and each period only when given.
    /// </summary>
    public static Dictionary<string, object?> Dict(string? mode = null, int? days = null, int? years = null)
    {
        var configuration = new Dictionary<string, object?>(StringComparer.Ordinal) { ["ObjectLockEnabled"] = "Enabled" };
        if (mode is not null)
        {
            var retention = new Dictionary<string, object?>(StringComparer.Ordinal) { ["Mode"] = mode };
            if (days is not null)
            {
                retention["Days"] = days;
            }

            if (years is not null)
            {
                retention["Years"] = years;
            }

            configuration["Rule"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["DefaultRetention"] = retention };
        }

        return configuration;
    }

    /// <summary>
    /// The bucket's stored lock configuration as boto3 parses it, read off the wire: the .NET SDK
    /// hands back an empty rule object where S3 wrote none.
    /// </summary>
    public static async Task<Dictionary<string, object?>> Read(FidelityContext ctx, string bucket)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var root = XElement.Parse(await S3CoreFidelity.RawBucketSubresource(ctx, bucket, "object-lock"));
        return (Dictionary<string, object?>)Parse(root)!;
    }

    /// <summary>
    /// <c>s3.put_object_lock_configuration(Bucket=bucket, ObjectLockConfiguration=Dict(mode, days, years))</c>.
    /// </summary>
    public static Task<PutObjectLockConfigurationResponse> Put(IAmazonS3 s3, string bucket, string? mode = null, int? days = null, int? years = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutObjectLockConfigurationAsync(new PutObjectLockConfigurationRequest
        {
            BucketName = bucket,
            ObjectLockConfiguration = new ObjectLockConfiguration
            {
                ObjectLockEnabled = ObjectLockEnabled.Enabled,
                Rule = mode is null ? null : new ObjectLockRule { DefaultRetention = new DefaultRetention { Mode = mode, Days = days, Years = years } },
            },
        });
    }

    private static object? Parse(XElement element)
    {
        if (!element.HasElements)
        {
            return element.Name.LocalName is "Days" or "Years" ? int.Parse(element.Value, CultureInfo.InvariantCulture) : element.Value;
        }

        return element.Elements().ToDictionary(e => e.Name.LocalName, Parse, StringComparer.Ordinal);
    }
}
