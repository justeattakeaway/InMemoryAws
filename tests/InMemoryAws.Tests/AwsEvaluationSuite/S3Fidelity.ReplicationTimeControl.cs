using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the S3 Replication Time Control ports share: the destination's <c>ReplicationTime</c> and
/// <c>Metrics</c> blocks as the checks write and compare them, and GetBucketReplication read as boto3
/// reads it (a refusal where the .NET SDK answers an empty success).
/// </summary>
public static partial class S3Fidelity
{
    /// <summary><c>{"Status": status, "Time": {"Minutes": minutes}}</c>; a null <paramref name="minutes"/> is <c>"Time": {}</c>.</summary>
    public static ReplicationTime RtcTime(string status, int? minutes) => new()
    {
        Status = new ReplicationTimeStatus(status),
        Time = minutes is { } m ? new ReplicationTimeValue { Minutes = m } : new ReplicationTimeValue(),
    };

    /// <summary><c>{"Status": status, "EventThreshold": {"Minutes": threshold}}</c>, each member left out when null.</summary>
    public static Metrics RtcMetrics(string? status, int? threshold) => new()
    {
        Status = status is null ? null : new MetricsStatus(status),
        EventThreshold = threshold is { } m ? new ReplicationTimeValue { Minutes = m } : null,
    };

    /// <summary>Python's <c>==</c> of a stored <c>ReplicationTime</c> against <c>{"Status": status, "Time": {"Minutes": minutes}}</c>.</summary>
    public static bool RtcTimeIs(ReplicationTime? value, string status, int minutes) =>
        value is not null && value.Status?.Value == status && value.Time?.Minutes == minutes;

    /// <summary>Python's <c>==</c> of stored <c>Metrics</c> against <c>{"Status": status, "EventThreshold": {"Minutes": threshold}}</c>.</summary>
    public static bool RtcMetricsIs(Metrics? value, string status, int threshold) =>
        value is not null && value.Status?.Value == status && value.EventThreshold?.Minutes == threshold;

    /// <summary><c>repr()</c> of a destination's <c>ReplicationTime</c> as boto3 parses it (<c>None</c> when absent).</summary>
    public static string RtcRepr(ReplicationTime? value)
    {
        if (value is null)
        {
            return "None";
        }

        var members = new List<string>();
        if (value.Status is not null)
        {
            members.Add($"'Status': {Py.Repr(value.Status.Value)}");
        }

        if (value.Time is not null)
        {
            members.Add($"'Time': {RtcRepr(value.Time)}");
        }

        return "{" + string.Join(", ", members) + "}";
    }

    /// <summary><c>repr()</c> of a destination's <c>Metrics</c> as boto3 parses it (<c>None</c> when absent).</summary>
    public static string RtcRepr(Metrics? value)
    {
        if (value is null)
        {
            return "None";
        }

        var members = new List<string>();
        if (value.Status is not null)
        {
            members.Add($"'Status': {Py.Repr(value.Status.Value)}");
        }

        if (value.EventThreshold is not null)
        {
            members.Add($"'EventThreshold': {RtcRepr(value.EventThreshold)}");
        }

        return "{" + string.Join(", ", members) + "}";
    }

    private static string RtcRepr(ReplicationTimeValue value) =>
        value.Minutes is { } minutes ? $"{{'Minutes': {minutes}}}" : "{}";

    /// <summary>
    /// <c>s3.get_bucket_replication(Bucket=bucket)["ReplicationConfiguration"]</c>, or null where boto3
    /// raises <c>ReplicationConfigurationNotFoundError</c>: the .NET SDK answers that 404 as an empty
    /// success, so whether a configuration exists is read off the wire first.
    /// </summary>
    public static async Task<ReplicationConfiguration?> ReplicationOrNone(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var (status, code, message) = await Raw(ctx, "GET", $"{bucket}?replication");
        if (code == "ReplicationConfigurationNotFoundError")
        {
            return null;
        }

        Ensure(status < 300, $"GetBucketReplication failed with {Repr((code, message))}");
        return (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration;
    }
}
