using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the metrics configuration ports (<c>s3-metrics-cfg-*</c>) share: building a configuration and its
/// filter arms, configurations and list pages as the dicts boto3 hands the checks (so they compare with
/// <see cref="Py.Equal"/> as the Python's <c>==</c> does), the checks' <c>_configs</c> and <c>_ids</c>,
/// Get's <c>NoSuchConfiguration</c>, read off the wire because the .NET SDK answers that 404 as an empty
/// success, and a Put of a document the SDK's model can't hold (a filter with no member, or two).
/// </summary>
public static partial class S3Fidelity
{
    /// <summary><c>{"Id": id[, "Filter": filter]}</c>.</summary>
    public static MetricsConfiguration Metrics(string id, MetricsFilter? filter = null) =>
        new() { MetricsId = id, MetricsFilter = filter };

    /// <summary><c>{"Prefix": prefix}</c>.</summary>
    public static MetricsFilter MetricsPrefix(string prefix) =>
        new() { MetricsFilterPredicate = new MetricsPrefixPredicate(prefix) };

    /// <summary><c>{"Tag": {"Key": key, "Value": value}}</c>.</summary>
    public static MetricsFilter MetricsTag(string key, string value) =>
        new() { MetricsFilterPredicate = new MetricsTagPredicate(new Tag { Key = key, Value = value }) };

    /// <summary><c>{"And": {["Prefix": prefix, ]"Tags": [...]}}</c>.</summary>
    public static MetricsFilter MetricsAnd(string? prefix, params (string Key, string Value)[] tags)
    {
        List<MetricsFilterPredicate> operands = prefix is null ? [] : [new MetricsPrefixPredicate(prefix)];
        operands.AddRange(tags.Select(t => new MetricsTagPredicate(new Tag { Key = t.Key, Value = t.Value })));
        return new MetricsFilter { MetricsFilterPredicate = new MetricsAndOperator(operands) };
    }

    /// <summary>
    /// <c>s3.put_bucket_metrics_configuration(Bucket=bucket, Id=id, MetricsConfiguration=configuration)</c>,
    /// the <c>Id</c> parameter being the document's unless <paramref name="id"/> is given.
    /// </summary>
    public static Task<PutBucketMetricsConfigurationResponse> PutMetrics(IAmazonS3 s3, string bucket, MetricsConfiguration configuration, string? id = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        ArgumentNullException.ThrowIfNull(configuration);
        return s3.PutBucketMetricsConfigurationAsync(new PutBucketMetricsConfigurationRequest
        {
            BucketName = bucket,
            MetricsId = id ?? configuration.MetricsId,
            MetricsConfiguration = configuration,
        });
    }

    /// <summary><c>s3.get_bucket_metrics_configuration(Bucket=bucket, Id=id)["MetricsConfiguration"]</c>, as boto3's dict.</summary>
    public static async Task<Dictionary<string, object?>> GetMetrics(IAmazonS3 s3, string bucket, string id)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return Boto((await s3.GetBucketMetricsConfigurationAsync(new GetBucketMetricsConfigurationRequest { BucketName = bucket, MetricsId = id })).MetricsConfiguration);
    }

    /// <summary><c>s3.delete_bucket_metrics_configuration(Bucket=bucket, Id=id)</c>.</summary>
    public static Task<DeleteBucketMetricsConfigurationResponse> DeleteMetrics(IAmazonS3 s3, string bucket, string id)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.DeleteBucketMetricsConfigurationAsync(new DeleteBucketMetricsConfigurationRequest { BucketName = bucket, MetricsId = id });
    }

    /// <summary><c>s3.list_bucket_metrics_configurations(Bucket=bucket[, ContinuationToken=token])</c>, one page.</summary>
    public static Task<ListBucketMetricsConfigurationsResponse> ListMetricsPage(IAmazonS3 s3, string bucket, string? continuationToken = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.ListBucketMetricsConfigurationsAsync(new ListBucketMetricsConfigurationsRequest { BucketName = bucket, ContinuationToken = continuationToken });
    }

    /// <summary><c>_configs(s3, bucket)</c>: every metrics configuration as boto3's dicts, in list order, following the continuation token.</summary>
    public static async Task<List<Dictionary<string, object?>>> MetricsConfigs(IAmazonS3 s3, string bucket)
    {
        var all = new List<Dictionary<string, object?>>();
        string? token = null;
        while (true)
        {
            var page = await ListMetricsPage(s3, bucket, token);
            all.AddRange((page.MetricsConfigurationList ?? []).Select(Boto));
            if (page.IsTruncated != true)
            {
                return all;
            }

            token = page.NextToken;
        }
    }

    /// <summary><c>_ids(s3, bucket)</c>: every metrics configuration Id, sorted.</summary>
    public static async Task<List<string>> MetricsIds(IAmazonS3 s3, string bucket) =>
        [.. (await MetricsConfigs(s3, bucket)).Select(c => (string)c["Id"]!).Order(StringComparer.Ordinal)];

    /// <summary>
    /// <c>_error(lambda: s3.get_bucket_metrics_configuration(Bucket=bucket, Id=id))</c>, read off the
    /// wire: the .NET SDK answers its 404 as an empty success.
    /// </summary>
    public static Task<AwsError> MetricsGetError(FidelityContext ctx, string bucket, string id) =>
        RawError(ctx, "GET", $"{bucket}?metrics&id={Uri.EscapeDataString(id)}", "the call succeeded where real AWS rejects it");

    /// <summary>
    /// PutBucketMetricsConfiguration sent as written: the <c>MetricsConfiguration</c> document holds
    /// <c>Id</c> and <c>&lt;Filter&gt;filterXml&lt;/Filter&gt;</c>, for filters the SDK's model can't hold.
    /// Returns the refusal, or null when the call succeeded.
    /// </summary>
    public static async Task<AwsError?> PutMetricsRaw(FidelityContext ctx, string bucket, string id, string filterXml)
    {
        var body = "<MetricsConfiguration xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"><Id>" + System.Security.SecurityElement.Escape(id) + "</Id><Filter>"
            + filterXml + "</Filter></MetricsConfiguration>";
        var (status, code, message) = await Raw(ctx, "PUT", $"{bucket}?metrics&id={Uri.EscapeDataString(id)}", body);
        return status < 300 ? null : new AwsError(code, message, (System.Net.HttpStatusCode)status, new AmazonS3Exception(message));
    }

    /// <summary>A ListBucketMetricsConfigurations page as boto3 hands it over without its <c>ResponseMetadata</c>.</summary>
    public static Dictionary<string, object?> Boto(ListBucketMetricsConfigurationsResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var body = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (response.Token is { } token)
        {
            body["ContinuationToken"] = token;
        }

        if (response.IsTruncated is { } truncated)
        {
            body["IsTruncated"] = truncated;
        }

        if (response.MetricsConfigurationList is { } list)
        {
            body["MetricsConfigurationList"] = list.Select(c => (object?)Boto(c)).ToList();
        }

        if (response.NextToken is { } next)
        {
            body["NextContinuationToken"] = next;
        }

        return body;
    }

    /// <summary>A metrics configuration as boto3 parses it: <c>{"Id": ...[, "Filter": ...]}</c>.</summary>
    public static Dictionary<string, object?> Boto(MetricsConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (configuration.MetricsId is { } id)
        {
            dict["Id"] = id;
        }

        if (Boto(configuration.MetricsFilter) is { } filter)
        {
            dict["Filter"] = filter;
        }

        return dict;
    }

    /// <summary>A boto3-style dict, for comparing with <see cref="Py.Equal"/>.</summary>
    public static Dictionary<string, object?> Dict(params (string Key, object? Value)[] entries)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in entries)
        {
            dict[key] = value;
        }

        return dict;
    }

    /// <summary><c>{"Key": key, "Value": value}</c>.</summary>
    public static Dictionary<string, object?> TagDict(string key, string value) => Dict(("Key", key), ("Value", value));
}
