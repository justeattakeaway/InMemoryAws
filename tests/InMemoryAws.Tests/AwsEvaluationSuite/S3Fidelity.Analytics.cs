using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the storage class analysis ports (<c>s3-analytics-*</c>) share: the checks' <c>_export_cfg</c>,
/// <c>_dest_arn</c>, <c>_configs</c> and <c>_cross_account</c> helpers, analytics configurations as the
/// dicts boto3 hands the checks (so they compare with <see cref="Py.Equal"/> as the Python's <c>==</c>
/// does), and the requests the .NET SDK can't make: reading Get's <c>NoSuchConfiguration</c> (it answers
/// that 404 as an empty success), and a document with a filter it can't express.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>_export_cfg(cfg_id, dest_arn, account=None, prefix=None, filt=None)</c>: a configuration
    /// exporting CSV (output schema <c>V_1</c>) to <paramref name="destinationArn"/>; the destination's
    /// <c>BucketAccountId</c> and <c>Prefix</c>, and the configuration's <c>Filter</c>, only when given.
    /// <paramref name="format"/> and <paramref name="schemaVersion"/> replace the valid values, for the
    /// checks that break one of them.
    /// </summary>
    public static AnalyticsConfiguration AnalyticsExport(
        string id,
        string destinationArn,
        string? account = null,
        string? prefix = null,
        AnalyticsFilter? filter = null,
        string format = "CSV",
        string schemaVersion = "V_1")
    {
        var destination = new AnalyticsS3BucketDestination
        {
            Format = format,
            BucketName = destinationArn,
        };
        if (account is not null)
        {
            destination.BucketAccountId = account;
        }

        if (prefix is not null)
        {
            destination.Prefix = prefix;
        }

        return new AnalyticsConfiguration
        {
            AnalyticsId = id,
            AnalyticsFilter = filter,
            StorageClassAnalysis = new StorageClassAnalysis
            {
                DataExport = new StorageClassAnalysisDataExport
                {
                    // The constructor keeps the value as given, so an unsupported version reaches the service.
                    OutputSchemaVersion = new StorageClassAnalysisSchemaVersion(schemaVersion),
                    Destination = new AnalyticsExportDestination { S3BucketDestination = destination },
                },
            },
        };
    }

    /// <summary><c>{"Id": id, "StorageClassAnalysis": {}}</c>, with <paramref name="filter"/> when given: analysis without an export.</summary>
    public static AnalyticsConfiguration AnalyticsWithoutExport(string id, AnalyticsFilter? filter = null) =>
        new() { AnalyticsId = id, AnalyticsFilter = filter, StorageClassAnalysis = new StorageClassAnalysis() };

    /// <summary><c>{"Prefix": prefix}</c>.</summary>
    public static AnalyticsFilter AnalyticsPrefixFilter(string prefix) =>
        new() { AnalyticsFilterPredicate = new AnalyticsPrefixPredicate(prefix) };

    /// <summary><c>{"Tag": {"Key": key, "Value": value}}</c>.</summary>
    public static AnalyticsFilter AnalyticsTagFilter(string key, string value) =>
        new() { AnalyticsFilterPredicate = new AnalyticsTagPredicate(new Tag { Key = key, Value = value }) };

    /// <summary><c>{"And": {"Prefix": prefix, "Tags": [...]}}</c>.</summary>
    public static AnalyticsFilter AnalyticsAndFilter(string? prefix, params (string Key, string Value)[] tags)
    {
        List<AnalyticsFilterPredicate> operands = prefix is null ? [] : [new AnalyticsPrefixPredicate(prefix)];
        operands.AddRange(tags.Select(t => new AnalyticsTagPredicate(new Tag { Key = t.Key, Value = t.Value })));
        return new AnalyticsFilter { AnalyticsFilterPredicate = new AnalyticsAndOperator(operands) };
    }

    /// <summary>
    /// <c>_dest_arn(ctx, label)</c>: the ARN of a destination bucket that is never created (S3 never
    /// resolves it, so an export can name a bucket in another account).
    /// </summary>
    public static string AnalyticsDestinationArn(string label) =>
        $"arn:aws:s3:::{FidelityContext.UniqueName("sim2real-scn-ana-dst-" + label + "-")}";

    /// <summary>
    /// <c>s3.put_bucket_analytics_configuration(Bucket=bucket, Id=id, AnalyticsConfiguration=configuration)</c>,
    /// the <c>Id</c> parameter being the document's unless <paramref name="id"/> is given.
    /// </summary>
    public static Task<PutBucketAnalyticsConfigurationResponse> PutAnalytics(
        IAmazonS3 s3, string bucket, AnalyticsConfiguration configuration, string? id = null, string? expectedBucketOwner = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        ArgumentNullException.ThrowIfNull(configuration);
        return s3.PutBucketAnalyticsConfigurationAsync(new PutBucketAnalyticsConfigurationRequest
        {
            BucketName = bucket,
            AnalyticsId = id ?? configuration.AnalyticsId,
            AnalyticsConfiguration = configuration,
            ExpectedBucketOwner = expectedBucketOwner,
        });
    }

    /// <summary><c>s3.get_bucket_analytics_configuration(Bucket=bucket, Id=id)["AnalyticsConfiguration"]</c>.</summary>
    public static async Task<AnalyticsConfiguration> GetAnalytics(IAmazonS3 s3, string bucket, string id)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return (await s3.GetBucketAnalyticsConfigurationAsync(new GetBucketAnalyticsConfigurationRequest { BucketName = bucket, AnalyticsId = id })).AnalyticsConfiguration;
    }

    /// <summary>
    /// <c>s3.list_bucket_analytics_configurations(Bucket=bucket[, ContinuationToken=token])</c>, one page.
    /// </summary>
    public static Task<ListBucketAnalyticsConfigurationsResponse> ListAnalyticsPage(
        IAmazonS3 s3, string bucket, string? continuationToken = null, string? expectedBucketOwner = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.ListBucketAnalyticsConfigurationsAsync(new ListBucketAnalyticsConfigurationsRequest
        {
            BucketName = bucket,
            ContinuationToken = continuationToken,
            ExpectedBucketOwner = expectedBucketOwner,
        });
    }

    /// <summary>
    /// A ListBucketAnalyticsConfigurations response's body as boto3 hands it over without its
    /// <c>ResponseMetadata</c>: only the members the response carried.
    /// </summary>
    public static Dictionary<string, object?> Boto(ListBucketAnalyticsConfigurationsResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var body = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (response.AnalyticsConfigurationList is { } list)
        {
            body["AnalyticsConfigurationList"] = list.Select(Boto).ToList();
        }

        if (response.ContinuationToken is { } token)
        {
            body["ContinuationToken"] = token;
        }

        if (response.IsTruncated is { } truncated)
        {
            body["IsTruncated"] = truncated;
        }

        if (response.NextContinuationToken is { } next)
        {
            body["NextContinuationToken"] = next;
        }

        return body;
    }

    /// <summary>
    /// <c>_configs(s3, bucket)</c>: every analytics configuration on the bucket, following
    /// <c>NextContinuationToken</c> (boto3 defines no paginator for the operation, and a page holds 100).
    /// </summary>
    public static async Task<List<AnalyticsConfiguration>> AnalyticsConfigs(IAmazonS3 s3, string bucket)
    {
        var all = new List<AnalyticsConfiguration>();
        string? token = null;
        while (true)
        {
            var page = await ListAnalyticsPage(s3, bucket, token);
            all.AddRange(page.AnalyticsConfigurationList ?? []);
            if (page.IsTruncated != true)
            {
                return all;
            }

            token = page.NextContinuationToken;
        }
    }

    /// <summary><c>[c["Id"] for c in _configs(s3, bucket)]</c>.</summary>
    public static async Task<List<string>> AnalyticsIds(IAmazonS3 s3, string bucket) =>
        [.. (await AnalyticsConfigs(s3, bucket)).Select(c => c.AnalyticsId)];

    /// <summary><c>{c["Id"]: c for c in _configs(s3, bucket)}</c>, as boto3 dicts.</summary>
    public static async Task<Dictionary<string, Dictionary<string, object?>>> AnalyticsById(IAmazonS3 s3, string bucket) =>
        (await AnalyticsConfigs(s3, bucket)).ToDictionary(c => c.AnalyticsId, Boto, StringComparer.Ordinal);

    /// <summary>
    /// <c>_cross_account(configs, owner)</c>: (Id, BucketAccountId) of every configuration whose export
    /// declares a <c>BucketAccountId</c> that is present and not <paramref name="owner"/>, sorted. A
    /// missing one is not cross-account.
    /// </summary>
    public static List<(string Id, string Account)> CrossAccount(IEnumerable<AnalyticsConfiguration> configurations, string owner)
    {
        ArgumentNullException.ThrowIfNull(configurations);
        return [.. configurations
            .Select(c => (Id: c.AnalyticsId, Account: c.StorageClassAnalysis?.DataExport?.Destination?.S3BucketDestination?.BucketAccountId))
            .Where(c => c.Account is not null && c.Account != owner)
            .Select(c => (c.Id, c.Account!))
            .OrderBy(c => c.Id, StringComparer.Ordinal)
            .ThenBy(c => c.Item2, StringComparer.Ordinal)];
    }

    /// <summary>
    /// <c>_error(lambda: s3.get_bucket_analytics_configuration(Bucket=bucket, Id=id))</c>, read off the
    /// wire: the .NET SDK answers its 404 as an empty success.
    /// </summary>
    public static Task<AwsError> AnalyticsGetError(FidelityContext ctx, string bucket, string id) =>
        RawError(ctx, "GET", $"{bucket}?analytics&id={Uri.EscapeDataString(id)}", "the call SUCCEEDED where real AWS rejects it");

    /// <summary>
    /// PutBucketAnalyticsConfiguration sent as written: the <c>AnalyticsConfiguration</c> document is
    /// <paramref name="configurationXml"/> (its child elements), for documents the SDK's model can't
    /// hold. Returns the refusal, or null when the call succeeded.
    /// </summary>
    public static async Task<AwsError?> PutAnalyticsRaw(FidelityContext ctx, string bucket, string id, string configurationXml)
    {
        var body = "<AnalyticsConfiguration xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">" + configurationXml + "</AnalyticsConfiguration>";
        var (status, code, message) = await Raw(ctx, "PUT", $"{bucket}?analytics&id={Uri.EscapeDataString(id)}", body);
        return status < 300 ? null : new AwsError(code, message, (System.Net.HttpStatusCode)status, new AmazonS3Exception(message));
    }

    /// <summary>
    /// The child elements of <paramref name="configuration"/>'s XML document, with
    /// <paramref name="filterXml"/> (the elements inside <c>Filter</c>) in place of its filter when given.
    /// </summary>
    public static string AnalyticsXml(AnalyticsConfiguration configuration, string? filterXml = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        static string E(string name, string? value) => value is null ? string.Empty : $"<{name}>{System.Security.SecurityElement.Escape(value)}</{name}>";
        static string TagXml(Tag tag) => $"<Tag>{E("Key", tag.Key)}{E("Value", tag.Value)}</Tag>";
        var xml = new System.Text.StringBuilder(E("Id", configuration.AnalyticsId));
        filterXml ??= configuration.AnalyticsFilter?.AnalyticsFilterPredicate switch
        {
            AnalyticsPrefixPredicate p => E("Prefix", p.Prefix),
            AnalyticsTagPredicate t => TagXml(t.Tag),
            AnalyticsAndOperator and => "<And>" + string.Concat((and.Operands ?? []).Select(o => o switch
            {
                AnalyticsPrefixPredicate p => E("Prefix", p.Prefix),
                AnalyticsTagPredicate t => TagXml(t.Tag),
                _ => string.Empty,
            })) + "</And>",
            _ => null,
        };
        if (filterXml is not null)
        {
            xml.Append("<Filter>").Append(filterXml).Append("</Filter>");
        }

        if (configuration.StorageClassAnalysis is { } analysis)
        {
            xml.Append("<StorageClassAnalysis>");
            if (analysis.DataExport is { } export)
            {
                var d = export.Destination?.S3BucketDestination;
                xml.Append("<DataExport>").Append(E("OutputSchemaVersion", export.OutputSchemaVersion?.Value))
                    .Append("<Destination><S3BucketDestination>")
                    .Append(E("Format", d?.Format)).Append(E("BucketAccountId", d?.BucketAccountId))
                    .Append(E("Bucket", d?.BucketName)).Append(E("Prefix", d?.Prefix))
                    .Append("</S3BucketDestination></Destination></DataExport>");
            }

            xml.Append("</StorageClassAnalysis>");
        }

        return xml.ToString();
    }

    /// <summary>An analytics configuration as boto3 parses it: a dict with only the members the document carried.</summary>
    public static Dictionary<string, object?> Boto(AnalyticsConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (configuration.AnalyticsId is { } id)
        {
            dict["Id"] = id;
        }

        if (Boto(configuration.AnalyticsFilter) is { } filter)
        {
            dict["Filter"] = filter;
        }

        if (configuration.StorageClassAnalysis is { } analysis)
        {
            var a = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (analysis.DataExport is { } export)
            {
                var e = new Dictionary<string, object?>(StringComparer.Ordinal);
                if (export.OutputSchemaVersion is { } version)
                {
                    e["OutputSchemaVersion"] = version.Value;
                }

                if (export.Destination is { } destination)
                {
                    var dest = new Dictionary<string, object?>(StringComparer.Ordinal);
                    if (destination.S3BucketDestination is { } s3)
                    {
                        var b = new Dictionary<string, object?>(StringComparer.Ordinal);
                        if (s3.Format is { } format)
                        {
                            b["Format"] = format;
                        }

                        if (s3.BucketAccountId is { } account)
                        {
                            b["BucketAccountId"] = account;
                        }

                        if (s3.BucketName is { } bucketArn)
                        {
                            b["Bucket"] = bucketArn;
                        }

                        if (s3.Prefix is { } prefix)
                        {
                            b["Prefix"] = prefix;
                        }

                        dest["S3BucketDestination"] = b;
                    }

                    e["Destination"] = dest;
                }

                a["DataExport"] = e;
            }

            dict["StorageClassAnalysis"] = a;
        }

        return dict;
    }

    /// <summary>
    /// An analytics configuration's <c>Filter</c> as boto3 parses it: <c>{"Prefix": ...}</c>,
    /// <c>{"Tag": {...}}</c> or <c>{"And": {"Prefix": ..., "Tags": [...]}}</c>; null when it has none.
    /// </summary>
    public static Dictionary<string, object?>? Boto(AnalyticsFilter? filter)
    {
        if (filter?.AnalyticsFilterPredicate is not { } predicate)
        {
            return null;
        }

        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        switch (predicate)
        {
            case AnalyticsPrefixPredicate p:
                dict["Prefix"] = p.Prefix;
                break;
            case AnalyticsTagPredicate t:
                dict["Tag"] = Boto(t.Tag);
                break;
            case AnalyticsAndOperator and:
                var a = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var operand in and.Operands ?? [])
                {
                    switch (operand)
                    {
                        case AnalyticsPrefixPredicate p:
                            a["Prefix"] = p.Prefix;
                            break;
                        case AnalyticsTagPredicate t:
                            if (!a.TryGetValue("Tags", out var tags))
                            {
                                a["Tags"] = tags = new List<object?>();
                            }

                            ((List<object?>)tags!).Add(Boto(t.Tag));
                            break;
                    }
                }

                dict["And"] = a;
                break;
        }

        return dict;
    }

    /// <summary>
    /// <c>d[k1][k2]...</c> over boto3 dicts, raising as Python's <c>KeyError</c> does when a member is missing.
    /// </summary>
    public static Dictionary<string, object?> Dig(Dictionary<string, object?> dict, params string[] path)
    {
        ArgumentNullException.ThrowIfNull(dict);
        ArgumentNullException.ThrowIfNull(path);
        var current = dict;
        foreach (var key in path)
        {
            current = current.TryGetValue(key, out var next) && next is Dictionary<string, object?> child
                ? child
                : throw FidelityAssert.Fail($"KeyError: {Py.Repr(key)} in {Py.Repr(current)}");
        }

        return current;
    }

    /// <summary><c>cfg["StorageClassAnalysis"]["DataExport"]["Destination"]["S3BucketDestination"]</c>.</summary>
    public static Dictionary<string, object?> AnalyticsDestinationOf(Dictionary<string, object?> configuration) =>
        Dig(configuration, "StorageClassAnalysis", "DataExport", "Destination", "S3BucketDestination");

    /// <summary>
    /// <c>_new_bucket(ctx, s3, prefix)</c> of the bucket walk: a bucket with an exact (already unique)
    /// name, in the check's region, emptied and deleted at cleanup.
    /// </summary>
    public static async Task<string> CreateNamedBucket(FidelityContext ctx, string name)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var request = new PutBucketRequest { BucketName = name, UseClientRegion = false };
        if (ctx.Region != "us-east-1")
        {
            request.PutBucketConfiguration = new PutBucketConfiguration { LocationConstraint = new BucketLocationConstraint(ctx.Region) };
        }

        var s3 = ctx.S3;
        await s3.PutBucketAsync(request);
        ctx.OnCleanup(() => EmptyAndDelete(s3, name));
        return name;
    }
}
