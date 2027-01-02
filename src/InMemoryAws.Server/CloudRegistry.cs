using InMemoryAws.Iam;

namespace InMemoryAws.Server;

/// <summary>
/// The server's accounts, each with a cloud of its own. They are isolated but for what their policies share: a request
/// for a topic of another account finds it through <see cref="AwsAccounts"/>, if the server has that account.
/// </summary>
internal sealed class CloudRegistry
{
    private readonly AwsAccounts _accounts = new();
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

        DefaultCloud = GetOrCreate(defaultAccountId);
    }

    public InMemoryAwsCloud GetOrCreate(string accountId)
    {
        return _accounts.GetOrAdd(accountId, CreateCloud);
    }

    /// <summary>The cloud that issued <paramref name="accessKey"/> to one of its users or sessions; null when none did.</summary>
    public InMemoryAwsCloud? FindIssuer(string accessKey) =>
        IamIds.AccountOf(accessKey) is { } accountId && _accounts.Find(accountId) is { } cloud && cloud.Iam.Issued(accessKey)
            ? cloud
            : null;

    public InMemoryAwsCloud DefaultCloud { get; }

    public List<string> AccountIds => _accounts.Ids.Order().ToList();

    /// <summary>How many of an account's latest operations are kept for the dashboard: a server can run for long.</summary>
    internal const int MaxOperations = 1000;

    private InMemoryAwsCloud CreateCloud(string accountId)
    {
        var cloud = new InMemoryAwsCloud
        {
            CurrentRegion = _region,
            CurrentAccountId = accountId,
            Accounts = _accounts,
            ServiceUrl = _serviceUrl,
            IamEnforcement = _iamEnforcement,
            UsageTrackingEnabled = true
        };
        cloud.UsageTracker.MaxOperations = MaxOperations;
        return cloud;
    }
}
