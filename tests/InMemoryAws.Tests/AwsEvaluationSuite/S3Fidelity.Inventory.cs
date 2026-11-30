using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the inventory configuration ports (<c>s3-inventory-*</c>) share: the configuration document the
/// checks write (enabled, current versions, daily, CSV to a destination ARN, each optional member only
/// when given), inventory configurations as the dicts boto3 hands the checks (so they compare with
/// <see cref="Py.Equal"/> as the Python's <c>==</c> does), the checks' <c>_configs_by_id</c> and
/// <c>_configuration_ids</c>, and Get's <c>NoSuchConfiguration</c>, read off the wire because the .NET
/// SDK answers that 404 as an empty success.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>{"Id": id, "IsEnabled": enabled, "IncludedObjectVersions": versions, "Schedule": {"Frequency":
    /// frequency}, "Destination": {"S3BucketDestination": {"Bucket": destinationArn, "Format": "CSV"}}}</c>,
    /// with the destination's <c>AccountId</c> and <c>Prefix</c>, the source <c>Filter</c>'s prefix and
    /// <c>OptionalFields</c> only when given.
    /// </summary>
    public static InventoryConfiguration Inventory(
        string id,
        string destinationArn,
        bool enabled = true,
        string? filterPrefix = null,
        string? destinationPrefix = null,
        string? accountId = null,
        string frequency = "Daily",
        IEnumerable<string>? optionalFields = null,
        string includedObjectVersions = "Current")
    {
        var destination = new InventoryS3BucketDestination { BucketName = destinationArn, InventoryFormat = InventoryFormat.CSV };
        if (accountId is not null)
        {
            destination.AccountId = accountId;
        }

        if (destinationPrefix is not null)
        {
            destination.Prefix = destinationPrefix;
        }

        var configuration = new InventoryConfiguration
        {
            InventoryId = id,
            IsEnabled = enabled,
            IncludedObjectVersions = new InventoryIncludedObjectVersions(includedObjectVersions),
            // The constructor keeps the value as given, so an unsupported frequency reaches the service.
            Schedule = new InventorySchedule { Frequency = new InventoryFrequency(frequency) },
            Destination = new InventoryDestination { S3BucketDestination = destination },
        };
        if (filterPrefix is not null)
        {
            configuration.InventoryFilter = new InventoryFilter { InventoryFilterPredicate = new InventoryPrefixPredicate(filterPrefix) };
        }

        if (optionalFields is not null)
        {
            configuration.InventoryOptionalFields = [.. optionalFields.Select(f => new InventoryOptionalField(f))];
        }

        return configuration;
    }

    /// <summary>
    /// <c>s3.put_bucket_inventory_configuration(Bucket=bucket, Id=id, InventoryConfiguration=configuration)</c>,
    /// the <c>Id</c> parameter being the document's unless <paramref name="id"/> is given.
    /// </summary>
    public static Task<PutBucketInventoryConfigurationResponse> PutInventory(IAmazonS3 s3, string bucket, InventoryConfiguration configuration, string? id = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        ArgumentNullException.ThrowIfNull(configuration);
        return s3.PutBucketInventoryConfigurationAsync(new PutBucketInventoryConfigurationRequest
        {
            BucketName = bucket,
            InventoryId = id ?? configuration.InventoryId,
            InventoryConfiguration = configuration,
        });
    }

    /// <summary><c>s3.get_bucket_inventory_configuration(Bucket=bucket, Id=id)["InventoryConfiguration"]</c>.</summary>
    public static async Task<InventoryConfiguration> GetInventory(IAmazonS3 s3, string bucket, string id)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return (await s3.GetBucketInventoryConfigurationAsync(new GetBucketInventoryConfigurationRequest { BucketName = bucket, InventoryId = id })).InventoryConfiguration;
    }

    /// <summary><c>s3.list_bucket_inventory_configurations(Bucket=bucket[, ContinuationToken=token])</c>, one page.</summary>
    public static Task<ListBucketInventoryConfigurationsResponse> ListInventoryPage(IAmazonS3 s3, string bucket, string? continuationToken = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.ListBucketInventoryConfigurationsAsync(new ListBucketInventoryConfigurationsRequest { BucketName = bucket, ContinuationToken = continuationToken });
    }

    /// <summary>
    /// A ListBucketInventoryConfigurations response's body as boto3 hands it over without its
    /// <c>ResponseMetadata</c>: only the members the response carried.
    /// </summary>
    public static Dictionary<string, object?> Boto(ListBucketInventoryConfigurationsResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var body = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (response.Token is { } token)
        {
            body["ContinuationToken"] = token;
        }

        if (response.InventoryConfigurationList is { } list)
        {
            body["InventoryConfigurationList"] = list.Select(Boto).ToList();
        }

        if (response.IsTruncated is { } truncated)
        {
            body["IsTruncated"] = truncated;
        }

        if (response.NextToken is { } next)
        {
            body["NextContinuationToken"] = next;
        }

        return body;
    }

    /// <summary>Every inventory configuration on the bucket, in list order, following the continuation token (100 a page).</summary>
    public static async Task<List<InventoryConfiguration>> InventoryConfigs(IAmazonS3 s3, string bucket)
    {
        var all = new List<InventoryConfiguration>();
        string? token = null;
        while (true)
        {
            var page = await ListInventoryPage(s3, bucket, token);
            all.AddRange(page.InventoryConfigurationList ?? []);
            if (page.IsTruncated != true)
            {
                return all;
            }

            token = page.NextToken;
        }
    }

    /// <summary><c>_configs_by_id(s3, bucket)</c>: every inventory configuration keyed by Id, as boto3 dicts.</summary>
    public static async Task<Dictionary<string, Dictionary<string, object?>>> InventoryById(IAmazonS3 s3, string bucket)
    {
        var byId = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var configuration in await InventoryConfigs(s3, bucket))
        {
            byId[configuration.InventoryId] = Boto(configuration);
        }

        return byId;
    }

    /// <summary><c>_configuration_ids(s3, bucket)</c>: every inventory configuration Id, sorted.</summary>
    public static async Task<List<string>> InventoryIds(IAmazonS3 s3, string bucket) =>
        [.. (await InventoryConfigs(s3, bucket)).Select(c => c.InventoryId).Order(StringComparer.Ordinal)];

    /// <summary>
    /// <c>_error(lambda: s3.get_bucket_inventory_configuration(Bucket=bucket, Id=id))</c>, read off the
    /// wire: the .NET SDK answers its 404 as an empty success.
    /// </summary>
    public static Task<AwsError> InventoryGetError(FidelityContext ctx, string bucket, string id) =>
        RawError(ctx, "GET", $"{bucket}?inventory&id={Uri.EscapeDataString(id)}", "the call succeeded; real AWS rejects it, so there is no error code");

    /// <summary>An inventory configuration as boto3 parses it: a dict with only the members the document carried.</summary>
    public static Dictionary<string, object?> Boto(InventoryConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (configuration.Destination is { } destination)
        {
            var d = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (destination.S3BucketDestination is { } s3)
            {
                var b = new Dictionary<string, object?>(StringComparer.Ordinal);
                if (s3.AccountId is { } account)
                {
                    b["AccountId"] = account;
                }

                if (s3.BucketName is { } bucketArn)
                {
                    b["Bucket"] = bucketArn;
                }

                if (s3.InventoryFormat is { } format)
                {
                    b["Format"] = format.Value;
                }

                if (s3.Prefix is { } prefix)
                {
                    b["Prefix"] = prefix;
                }

                if (s3.InventoryEncryption is { } encryption)
                {
                    var e = new Dictionary<string, object?>(StringComparer.Ordinal);
                    if (encryption.SSES3 is not null)
                    {
                        e["SSES3"] = new Dictionary<string, object?>(StringComparer.Ordinal);
                    }

                    if (encryption.SSEKMS is { } kms)
                    {
                        e["SSEKMS"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["KeyId"] = kms.KeyId };
                    }

                    b["Encryption"] = e;
                }

                d["S3BucketDestination"] = b;
            }

            dict["Destination"] = d;
        }

        if (configuration.IsEnabled is { } enabled)
        {
            dict["IsEnabled"] = enabled;
        }

        if (configuration.InventoryFilter?.InventoryFilterPredicate is InventoryPrefixPredicate filter)
        {
            dict["Filter"] = new Dictionary<string, object?>(StringComparer.Ordinal) { ["Prefix"] = filter.Prefix };
        }

        if (configuration.InventoryId is { } id)
        {
            dict["Id"] = id;
        }

        if (configuration.IncludedObjectVersions is { } versions)
        {
            dict["IncludedObjectVersions"] = versions.Value;
        }

        if (configuration.InventoryOptionalFields is { } fields)
        {
            dict["OptionalFields"] = fields.Select(f => (object?)f.Value).ToList();
        }

        if (configuration.Schedule is { } schedule)
        {
            var s = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (schedule.Frequency is { } frequency)
            {
                s["Frequency"] = frequency.Value;
            }

            dict["Schedule"] = s;
        }

        return dict;
    }
}
