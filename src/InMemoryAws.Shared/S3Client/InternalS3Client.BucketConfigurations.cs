using System.Net;
using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

/// <summary>
/// A bucket's named configurations: metrics, analytics and S3 Intelligent-Tiering (inventory is in
/// <c>InternalS3Client.Inventory.cs</c>). Each kind is a set keyed by id, kept as sent once it
/// passes S3's checks and answered back; the cloud publishes no metrics, runs no analysis and
/// moves no objects between tiers.
/// </summary>
internal sealed partial class InternalS3Client
{
    /// <summary>How many configurations of each kind a bucket may hold.</summary>
    private const int MaxBucketConfigurations = 1000;

    /// <summary>How many configurations one List call answers.</summary>
    private const int BucketConfigurationPageSize = 100;

    public override Task<PutBucketMetricsConfigurationOutput> PutBucketMetricsConfigurationAsync(PutBucketMetricsConfigurationRequest request, CancellationToken cancellationToken)
    {
        var configuration = request.MetricsConfiguration ?? throw S3Errors.MalformedXml();
        CheckConfigurationIds(request.Id, configuration.Id);
        if (configuration.Filter is { } filter
            && (filter.Prefix is null ? 0 : 1) + (filter.Tag is null ? 0 : 1) + (filter.AccessPointArn is null ? 0 : 1) + (filter.And is null ? 0 : 1) > 1)
        {
            throw S3Errors.MalformedXml();
        }

        PutConfiguration(request.Bucket, b => b.MetricsConfigurations, request.Id!, configuration);
        return Task.FromResult(new PutBucketMetricsConfigurationOutput());
    }

    public override Task<GetBucketMetricsConfigurationOutput> GetBucketMetricsConfigurationAsync(GetBucketMetricsConfigurationRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new GetBucketMetricsConfigurationOutput { MetricsConfiguration = GetConfiguration(request.Bucket, b => b.MetricsConfigurations, request.Id) });

    public override Task<DeleteBucketMetricsConfigurationOutput> DeleteBucketMetricsConfigurationAsync(DeleteBucketMetricsConfigurationRequest request, CancellationToken cancellationToken)
    {
        DeleteConfiguration(request.Bucket, b => b.MetricsConfigurations, request.Id);
        return Task.FromResult(new DeleteBucketMetricsConfigurationOutput());
    }

    public override Task<ListBucketMetricsConfigurationsOutput> ListBucketMetricsConfigurationsAsync(ListBucketMetricsConfigurationsRequest request, CancellationToken cancellationToken)
    {
        var (page, truncated, next) = ListConfigurations(request.Bucket, b => b.MetricsConfigurations, request.ContinuationToken);
        return Task.FromResult(new ListBucketMetricsConfigurationsOutput
        {
            IsTruncated = truncated,
            ContinuationToken = request.ContinuationToken,
            NextContinuationToken = next,
            MetricsConfigurationList = page,
        });
    }

    /// <summary>
    /// Stores a storage class analysis configuration, checked in S3's order: the document against
    /// the schema (a closed <c>CSV</c> format and <c>V_1</c> output schema, a filter of one
    /// predicate, no empty <c>BucketAccountId</c>), then the id, then that the document's id is the
    /// query's, then the export destination's ARN (never resolved: a destination in another account
    /// can be declared). <c>BucketAccountId</c> is kept as an opaque string.
    /// </summary>
    public override Task<PutBucketAnalyticsConfigurationOutput> PutBucketAnalyticsConfigurationAsync(PutBucketAnalyticsConfigurationRequest request, CancellationToken cancellationToken)
    {
        var configuration = request.AnalyticsConfiguration ?? throw S3Errors.MalformedXml();
        var export = configuration.StorageClassAnalysis?.DataExport;
        if (export is not null
            && export is not { OutputSchemaVersion: "V_1", Destination.S3BucketDestination: { Format: "CSV", Bucket: not null, BucketAccountId: null or { Length: > 0 } } })
        {
            throw S3Errors.MalformedXml();
        }
        if (configuration.StorageClassAnalysis is null || configuration.Id is null
            || (configuration.Filter is { } filter && (filter.Prefix is null ? 0 : 1) + (filter.Tag is null ? 0 : 1) + (filter.And is null ? 0 : 1) > 1))
        {
            throw S3Errors.MalformedXml();
        }

        CheckConfigurationIdFormat(request.Id, "Config Id should not be more than 1 char and less than 64 chars in length");
        if (!string.Equals(request.Id, configuration.Id, StringComparison.Ordinal))
        {
            throw S3Errors.MalformedXml();
        }

        if (export?.Destination?.S3BucketDestination?.Bucket is { } destinationArn)
        {
            CheckDestinationBucketArn(destinationArn);
        }

        PutConfiguration(request.Bucket, b => b.AnalyticsConfigurations, request.Id!, configuration);
        return Task.FromResult(new PutBucketAnalyticsConfigurationOutput());
    }

    public override Task<GetBucketAnalyticsConfigurationOutput> GetBucketAnalyticsConfigurationAsync(GetBucketAnalyticsConfigurationRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new GetBucketAnalyticsConfigurationOutput { AnalyticsConfiguration = GetConfiguration(request.Bucket, b => b.AnalyticsConfigurations, request.Id) });

    public override Task<DeleteBucketAnalyticsConfigurationOutput> DeleteBucketAnalyticsConfigurationAsync(DeleteBucketAnalyticsConfigurationRequest request, CancellationToken cancellationToken)
    {
        DeleteConfiguration(request.Bucket, b => b.AnalyticsConfigurations, request.Id);
        return Task.FromResult(new DeleteBucketAnalyticsConfigurationOutput());
    }

    public override Task<ListBucketAnalyticsConfigurationsOutput> ListBucketAnalyticsConfigurationsAsync(ListBucketAnalyticsConfigurationsRequest request, CancellationToken cancellationToken)
    {
        var (page, truncated, next) = ListConfigurations(request.Bucket, b => b.AnalyticsConfigurations, request.ContinuationToken);
        return Task.FromResult(new ListBucketAnalyticsConfigurationsOutput
        {
            IsTruncated = truncated,
            ContinuationToken = request.ContinuationToken,
            NextContinuationToken = next,
            AnalyticsConfigurationList = page,
        });
    }

    /// <summary>
    /// Stores an S3 Intelligent-Tiering configuration: enabled or disabled, filtered on no empty tag
    /// key, with one or two tierings, each to a distinct archive tier after its days (90 to 730 for <c>ARCHIVE_ACCESS</c>, 180 to
    /// 730 for <c>DEEP_ARCHIVE_ACCESS</c>).
    /// </summary>
    public override Task<PutBucketIntelligentTieringConfigurationOutput> PutBucketIntelligentTieringConfigurationAsync(PutBucketIntelligentTieringConfigurationRequest request, CancellationToken cancellationToken)
    {
        var configuration = request.IntelligentTieringConfiguration ?? throw S3Errors.MalformedXml();
        CheckConfigurationIds(request.Id, configuration.Id);
        if (configuration.Status is not ("Enabled" or "Disabled") || configuration.Tierings is not { Count: > 0 and <= 2 } tierings)
        {
            throw S3Errors.MalformedXml();
        }

        if (configuration.Filter is { } filter
            && (filter.Tag is { Key: null or "" } || (filter.And?.Tags?.Any(t => string.IsNullOrEmpty(t.Key)) ?? false)))
        {
            throw new S3Exception("InvalidTag", "Tag Key cannot be null or empty.", HttpStatusCode.BadRequest);
        }

        var tiers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tiering in tierings)
        {
            var (low, high) = tiering.AccessTier switch
            {
                "ARCHIVE_ACCESS" => (90, 730),
                "DEEP_ARCHIVE_ACCESS" => (180, 730),
                _ => throw S3Errors.MalformedXml(),
            };
            if (!tiers.Add(tiering.AccessTier!))
            {
                throw S3Errors.InvalidArgument("The Intelligent-Tiering configuration contains a duplicate access tier.");
            }

            if (tiering.Days is not { } days || days < low)
            {
                throw new S3Exception("InvalidAccessTier", $"Days specified in {tiering.AccessTier} tier should not be less than {low}.", HttpStatusCode.BadRequest);
            }

            if (days > high)
            {
                throw new S3Exception("InvalidAccessTier", $"Days specified in {tiering.AccessTier} tier should not be more than {high}.", HttpStatusCode.BadRequest);
            }
        }

        PutConfiguration(request.Bucket, b => b.IntelligentTieringConfigurations, request.Id!, configuration);
        return Task.FromResult(new PutBucketIntelligentTieringConfigurationOutput());
    }

    public override Task<GetBucketIntelligentTieringConfigurationOutput> GetBucketIntelligentTieringConfigurationAsync(GetBucketIntelligentTieringConfigurationRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new GetBucketIntelligentTieringConfigurationOutput
        {
            IntelligentTieringConfiguration = GetConfiguration(request.Bucket, b => b.IntelligentTieringConfigurations, request.Id),
        });

    public override Task<DeleteBucketIntelligentTieringConfigurationOutput> DeleteBucketIntelligentTieringConfigurationAsync(DeleteBucketIntelligentTieringConfigurationRequest request, CancellationToken cancellationToken)
    {
        DeleteConfiguration(request.Bucket, b => b.IntelligentTieringConfigurations, request.Id);
        return Task.FromResult(new DeleteBucketIntelligentTieringConfigurationOutput());
    }

    public override Task<ListBucketIntelligentTieringConfigurationsOutput> ListBucketIntelligentTieringConfigurationsAsync(ListBucketIntelligentTieringConfigurationsRequest request, CancellationToken cancellationToken)
    {
        var (page, truncated, next) = ListConfigurations(request.Bucket, b => b.IntelligentTieringConfigurations, request.ContinuationToken);
        return Task.FromResult(new ListBucketIntelligentTieringConfigurationsOutput
        {
            IsTruncated = truncated,
            ContinuationToken = request.ContinuationToken,
            NextContinuationToken = next,
            IntelligentTieringConfigurationList = page,
        });
    }

    /// <summary>
    /// A configuration's id, in the query and in the body, as S3's schema has it: 1 to 64 letters,
    /// digits, periods, dashes and underscores, the same in both places.
    /// </summary>
    private static void CheckConfigurationIds(string? queryId, string? bodyId)
    {
        if (!IsConfigurationId(queryId) || !IsConfigurationId(bodyId))
        {
            throw S3Errors.MalformedXml();
        }

        if (!string.Equals(queryId, bodyId, StringComparison.Ordinal))
        {
            throw S3Errors.InvalidArgument("Configuration ID in the request query string does not match the ID in the request body.", "id", queryId);
        }
    }

    /// <summary>
    /// A configuration id as the analytics (and S3 Intelligent-Tiering) operations check it themselves,
    /// rather than through the schema: too long, or a character outside the pattern, is
    /// <c>InvalidConfigId</c>. Each kind words the length refusal its own way.
    /// </summary>
    private static void CheckConfigurationIdFormat(string? id, string lengthMessage)
    {
        if (id is not { Length: > 0 and <= 64 })
        {
            throw new S3Exception("InvalidConfigId", lengthMessage, HttpStatusCode.BadRequest);
        }

        if (!IsConfigurationId(id))
        {
            throw new S3Exception("InvalidConfigId", @"Config Id does not match the pattern ^[a-zA-Z0-9\-_.]+$", HttpStatusCode.BadRequest);
        }
    }

    /// <summary>
    /// An export destination's bucket ARN, parsed but never resolved: <c>arn:{partition}:s3:::{bucket}</c>,
    /// with no region.
    /// </summary>
    private static void CheckDestinationBucketArn(string arn)
    {
        var parts = arn.Split([':'], 6);
        if (parts.Length != 6 || parts[0] != "arn" || parts[1].Length == 0 || parts[2] != "s3" || parts[5].Length == 0)
        {
            throw new S3Exception("InvalidDestination", "Invalid bucket ARN.", HttpStatusCode.BadRequest);
        }

        if (parts[3].Length > 0)
        {
            throw new S3Exception("InvalidDestination", "Bucket ARN should not specify a region.", HttpStatusCode.BadRequest);
        }
    }

    private static bool IsConfigurationId(string? id) =>
        id is { Length: > 0 and <= 64 } && id.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '-' or '_');

    private void PutConfiguration<T>(string? bucketName, Func<S3Bucket, SortedDictionary<string, T>> set, string id, T configuration)
    {
        lock (Store.Gate)
        {
            var configurations = set(GetBucket(bucketName));
            if (!configurations.ContainsKey(id) && configurations.Count >= MaxBucketConfigurations)
            {
                throw new S3Exception(
                    "TooManyConfigurations",
                    "You have attempted to create more configurations than the 1000 allowed.",
                    HttpStatusCode.BadRequest);
            }

            configurations[id] = configuration;
        }
    }

    private T GetConfiguration<T>(string? bucketName, Func<S3Bucket, SortedDictionary<string, T>> set, string? id)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(bucketName);
            return id is not null && set(bucket).TryGetValue(id, out var configuration) ? configuration : throw NoSuchBucketConfiguration(bucket);
        }
    }

    private void DeleteConfiguration<T>(string? bucketName, Func<S3Bucket, SortedDictionary<string, T>> set, string? id)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(bucketName);
            if (id is null || !set(bucket).Remove(id))
            {
                throw NoSuchBucketConfiguration(bucket);
            }
        }
    }

    /// <summary>
    /// A page of a bucket's configurations of one kind, in id order, from the one after the
    /// continuation token's id; with whether more follow, and the token for them.
    /// </summary>
    private (List<T>? Page, bool Truncated, string? Next) ListConfigurations<T>(
        string? bucketName, Func<S3Bucket, SortedDictionary<string, T>> set, string? continuationToken)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(bucketName);
            var after = DecodeConfigurationToken(bucket, continuationToken);
            var remaining = set(bucket).Where(c => after is null || string.CompareOrdinal(c.Key, after) > 0).ToList();
            var page = remaining.Take(BucketConfigurationPageSize).ToList();
            var truncated = remaining.Count > page.Count;
            return (page.Count == 0 ? null : [.. page.Select(c => c.Value)], truncated, truncated ? EncodeConfigurationToken(bucket, page[^1].Key) : null);
        }
    }

    /// <summary>
    /// A configuration list's continuation token: the bucket that minted it and the last id listed,
    /// opaque to the caller.
    /// </summary>
    private static string EncodeConfigurationToken(S3Bucket bucket, string lastId) => EncodeToken(bucket.Name + "/" + lastId);

    /// <summary>
    /// The last id a configuration list's token names. A token S3 never minted is
    /// <c>MalformedContinuationToken</c>; one minted for another bucket fails as S3 fails it, with an
    /// internal error.
    /// </summary>
    private static string? DecodeConfigurationToken(S3Bucket bucket, string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        string decoded;
        try
        {
            decoded = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(token!));
        }
        catch (FormatException)
        {
            throw MalformedConfigurationToken();
        }

        var parts = decoded.Split(['/'], 2);
        if (parts.Length != 2 || parts[0].Length == 0)
        {
            throw MalformedConfigurationToken();
        }

        return string.Equals(parts[0], bucket.Name, StringComparison.Ordinal)
            ? parts[1]
            : throw new S3Exception("InternalError", "We encountered an internal error. Please try again.", HttpStatusCode.InternalServerError);
    }

    private static S3Exception MalformedConfigurationToken() =>
        new("MalformedContinuationToken", "The continuation-token you provided invalid.", HttpStatusCode.BadRequest);

    private static S3Exception NoSuchBucketConfiguration(S3Bucket bucket) =>
        S3Errors.NoSuchConfiguration("NoSuchConfiguration", "The specified configuration does not exist.", bucket.Name);
}

/// <summary>A bucket's named configurations, each kind by id in ordinal order.</summary>
internal sealed partial class S3Bucket
{
    public SortedDictionary<string, MetricsConfiguration> MetricsConfigurations { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, AnalyticsConfiguration> AnalyticsConfigurations { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, IntelligentTieringConfiguration> IntelligentTieringConfigurations { get; } = new(StringComparer.Ordinal);
}
