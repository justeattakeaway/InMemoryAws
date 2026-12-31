using System.Collections.Concurrent;
using InMemoryAws.Iam;

namespace InMemoryAws.Server;

internal sealed class CloudRegistry
{
    private readonly ConcurrentDictionary<string, InMemoryAwsCloud> _clouds = new();
    private readonly string _region;
    private readonly Uri _serviceUrl;
    private readonly IamEnforcement _iamEnforcement;

    public string DefaultAccountId { get; }

    public CloudRegistry(string defaultAccountId, string region, Uri serviceUrl, IamEnforcement iamEnforcement = IamEnforcement.Audit)
    {
        DefaultAccountId = defaultAccountId;
        _region = region;
        _serviceUrl = serviceUrl;
        _iamEnforcement = iamEnforcement;

        _clouds[defaultAccountId] = CreateCloud(defaultAccountId);
    }

    public InMemoryAwsCloud GetOrCreate(string accountId)
    {
        return _clouds.GetOrAdd(accountId, CreateCloud);
    }

    /// <summary>The cloud that issued <paramref name="accessKey"/> to one of its users or sessions; null when none did.</summary>
    public InMemoryAwsCloud? FindIssuer(string accessKey) =>
        IamIds.AccountOf(accessKey) is { } accountId && _clouds.TryGetValue(accountId, out var cloud) && cloud.Iam.Issued(accessKey)
            ? cloud
            : null;

    public InMemoryAwsCloud DefaultCloud => _clouds[DefaultAccountId];

    public List<string> AccountIds => _clouds.Keys.Order().ToList();

    /// <summary>How many of an account's latest operations are kept for the dashboard: a server can run for long.</summary>
    internal const int MaxOperations = 1000;

    private InMemoryAwsCloud CreateCloud(string accountId)
    {
        var cloud = new InMemoryAwsCloud
        {
            CurrentRegion = _region,
            CurrentAccountId = accountId,
            ServiceUrl = _serviceUrl,
            IamEnforcement = _iamEnforcement,
            UsageTrackingEnabled = true
        };
        cloud.UsageTracker.MaxOperations = MaxOperations;
        return cloud;
    }
}
