using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the S3 Intelligent-Tiering configuration ports share: building a configuration, configurations
/// as the dicts boto3 hands the checks (so they compare with <see cref="Py.Equal"/> as the Python's
/// <c>==</c> does), listing every Id, and Get's <c>NoSuchConfiguration</c>, read off the wire because the
/// .NET SDK answers that 404 as an empty success.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>{"Id": id, "Status": status, "Tierings": [{"Days": days, "AccessTier": tier}, ...]}</c>, with
    /// <paramref name="filter"/> when given. Status and tiers keep the values as given (the constructors
    /// don't intern them), so an unknown one reaches the service.
    /// </summary>
    public static IntelligentTieringConfiguration Tiering(string id, string status, IntelligentTieringFilter? filter, params (int Days, string Tier)[] tierings) => new()
    {
        IntelligentTieringId = id,
        Status = new IntelligentTieringStatus(status),
        IntelligentTieringFilter = filter,
        Tierings = [.. tierings.Select(t => new Tiering { Days = t.Days, AccessTier = new IntelligentTieringAccessTier(t.Tier) })],
    };

    /// <summary><c>{"And": {"Prefix": prefix, "Tags": [...]}}</c>.</summary>
    public static IntelligentTieringFilter TieringAndFilter(string? prefix, params (string Key, string Value)[] tags)
    {
        List<IntelligentTieringFilterPredicate> operands = prefix is null ? [] : [new IntelligentTieringPrefixPredicate(prefix)];
        operands.AddRange(tags.Select(t => new IntelligentTieringTagPredicate(new Tag { Key = t.Key, Value = t.Value })));
        return new IntelligentTieringFilter { IntelligentTieringFilterPredicate = new IntelligentTieringAndOperator(operands) };
    }

    /// <summary><c>{"Prefix": prefix}</c>.</summary>
    public static IntelligentTieringFilter TieringPrefixFilter(string prefix) =>
        new() { IntelligentTieringFilterPredicate = new IntelligentTieringPrefixPredicate(prefix) };

    /// <summary><c>{"Tag": {"Key": key, "Value": value}}</c>.</summary>
    public static IntelligentTieringFilter TieringTagFilter(string key, string value) =>
        new() { IntelligentTieringFilterPredicate = new IntelligentTieringTagPredicate(new Tag { Key = key, Value = value }) };

    /// <summary>
    /// <c>s3.put_bucket_intelligent_tiering_configuration(Bucket=bucket, Id=id, IntelligentTieringConfiguration=configuration)</c>,
    /// the <c>Id</c> parameter being the document's unless <paramref name="id"/> is given.
    /// </summary>
    public static Task<PutBucketIntelligentTieringConfigurationResponse> PutTiering(IAmazonS3 s3, string bucket, IntelligentTieringConfiguration configuration, string? id = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        ArgumentNullException.ThrowIfNull(configuration);
        return s3.PutBucketIntelligentTieringConfigurationAsync(new PutBucketIntelligentTieringConfigurationRequest
        {
            BucketName = bucket,
            IntelligentTieringId = id ?? configuration.IntelligentTieringId,
            IntelligentTieringConfiguration = configuration,
        });
    }

    /// <summary><c>s3.get_bucket_intelligent_tiering_configuration(Bucket=bucket, Id=id)["IntelligentTieringConfiguration"]</c>.</summary>
    public static async Task<IntelligentTieringConfiguration> GetTiering(IAmazonS3 s3, string bucket, string id)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return (await s3.GetBucketIntelligentTieringConfigurationAsync(new GetBucketIntelligentTieringConfigurationRequest { BucketName = bucket, IntelligentTieringId = id }))
            .IntelligentTieringConfiguration;
    }

    /// <summary><c>s3.list_bucket_intelligent_tiering_configurations(Bucket=bucket[, ContinuationToken=token])</c>, one page.</summary>
    public static Task<ListBucketIntelligentTieringConfigurationsResponse> ListTieringPage(IAmazonS3 s3, string bucket, string? continuationToken = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.ListBucketIntelligentTieringConfigurationsAsync(new ListBucketIntelligentTieringConfigurationsRequest { BucketName = bucket, ContinuationToken = continuationToken });
    }

    /// <summary><c>[e["Id"] for e in _list_page(s3, bucket).get("IntelligentTieringConfigurationList") or []]</c>: one page's Ids, in list order.</summary>
    public static async Task<List<string>> TieringPageIds(IAmazonS3 s3, string bucket) =>
        [.. ((await ListTieringPage(s3, bucket)).IntelligentTieringConfigurationList ?? []).Select(c => c.IntelligentTieringId)];

    /// <summary><c>_list_page(s3, bucket, ...)</c>: a ListBucketIntelligentTieringConfigurations page as boto3 hands it over without its <c>ResponseMetadata</c>.</summary>
    public static Dictionary<string, object?> Boto(ListBucketIntelligentTieringConfigurationsResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var body = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (response.ContinuationToken is { } token)
        {
            body["ContinuationToken"] = token;
        }

        if (response.IntelligentTieringConfigurationList is { } list)
        {
            body["IntelligentTieringConfigurationList"] = list.Select(c => (object?)Boto(c)).ToList();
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

    /// <summary><c>s3.delete_bucket_intelligent_tiering_configuration(Bucket=bucket, Id=id)</c>.</summary>
    public static Task<DeleteBucketIntelligentTieringConfigurationResponse> DeleteTiering(IAmazonS3 s3, string bucket, string id)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.DeleteBucketIntelligentTieringConfigurationAsync(new DeleteBucketIntelligentTieringConfigurationRequest { BucketName = bucket, IntelligentTieringId = id });
    }

    /// <summary>Every S3 Intelligent-Tiering configuration on the bucket, in list order, following the continuation token.</summary>
    public static async Task<List<IntelligentTieringConfiguration>> TieringConfigs(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var all = new List<IntelligentTieringConfiguration>();
        string? token = null;
        while (true)
        {
            var page = await s3.ListBucketIntelligentTieringConfigurationsAsync(new ListBucketIntelligentTieringConfigurationsRequest { BucketName = bucket, ContinuationToken = token });
            all.AddRange(page.IntelligentTieringConfigurationList ?? []);
            if (page.IsTruncated != true)
            {
                return all;
            }

            token = page.NextContinuationToken;
        }
    }

    /// <summary>
    /// The rejection checks' positive control: <paramref name="control"/> is put, and must read back
    /// verbatim before the refused document is sent.
    /// </summary>
    public static async Task PutTieringControl(IAmazonS3 s3, string bucket, IntelligentTieringConfiguration control)
    {
        ArgumentNullException.ThrowIfNull(control);
        await PutTiering(s3, bucket, control);
        var stored = Boto(await GetTiering(s3, bucket, control.IntelligentTieringId));
        FidelityAssert.Ensure(Py.Equal(stored, Boto(control)), $"the positive control must be accepted and read back verbatim; got {Py.Repr(stored)}");
    }

    /// <summary>The rejection checks' closing assertion: the bucket lists only the control's Id, so the refused Put stored nothing.</summary>
    public static async Task EnsureTieringStoredNothing(IAmazonS3 s3, string bucket, string controlId)
    {
        var ids = await TieringPageIds(s3, bucket);
        FidelityAssert.Ensure(ids.SequenceEqual([controlId]), $"a refused Put must store nothing; the bucket lists {Py.Repr(ids)}");
    }

    /// <summary>
    /// <c>_error(lambda: s3.get_bucket_intelligent_tiering_configuration(Bucket=bucket, Id=id))</c>, read
    /// off the wire: the .NET SDK answers its 404 as an empty success.
    /// </summary>
    public static Task<AwsError> TieringGetError(FidelityContext ctx, string bucket, string id) =>
        RawError(ctx, "GET", $"{bucket}?intelligent-tiering&id={Uri.EscapeDataString(id)}", "the call was expected to be refused but succeeded");

    /// <summary>An S3 Intelligent-Tiering configuration as boto3 parses it: a dict with only the members the document carried.</summary>
    public static Dictionary<string, object?> Boto(IntelligentTieringConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (configuration.IntelligentTieringId is { } id)
        {
            dict["Id"] = id;
        }

        if (Boto(configuration.IntelligentTieringFilter) is { } filter)
        {
            dict["Filter"] = filter;
        }

        if (configuration.Status is { } status)
        {
            dict["Status"] = status.Value;
        }

        if (configuration.Tierings is { } tierings)
        {
            dict["Tierings"] = tierings.Select(t =>
            {
                var d = new Dictionary<string, object?>(StringComparer.Ordinal);
                if (t.Days is { } days)
                {
                    d["Days"] = days;
                }

                if (t.AccessTier is { } tier)
                {
                    d["AccessTier"] = tier.Value;
                }

                return (object?)d;
            }).ToList();
        }

        return dict;
    }

    /// <summary>
    /// An S3 Intelligent-Tiering configuration's <c>Filter</c> as boto3 parses it: <c>{"Prefix": ...}</c>,
    /// <c>{"Tag": {...}}</c> or <c>{"And": {"Prefix": ..., "Tags": [...]}}</c>; null when it has none.
    /// </summary>
    public static Dictionary<string, object?>? Boto(IntelligentTieringFilter? filter)
    {
        if (filter?.IntelligentTieringFilterPredicate is not { } predicate)
        {
            return null;
        }

        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        switch (predicate)
        {
            case IntelligentTieringPrefixPredicate p:
                dict["Prefix"] = p.Prefix;
                break;
            case IntelligentTieringTagPredicate t:
                dict["Tag"] = Boto(t.Tag);
                break;
            case IntelligentTieringAndOperator and:
                var a = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var operand in and.Operands ?? [])
                {
                    switch (operand)
                    {
                        case IntelligentTieringPrefixPredicate p:
                            a["Prefix"] = p.Prefix;
                            break;
                        case IntelligentTieringTagPredicate t:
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
}
