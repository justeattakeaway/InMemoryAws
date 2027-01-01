using System.Collections.Concurrent;

namespace InMemoryAws;

/// <summary>
/// The accounts of a host that serves several, as the server does, each with a cloud of its own. A cloud made with
/// them (<see cref="InMemoryAwsCloud.Accounts"/>) can find a resource that an ARN says is another account's. The
/// library's clouds have none: each is the only account there is.
/// </summary>
/// <remarks>
/// Nothing but <see cref="GetOrAdd"/> creates an account, so that a request can name one without bringing it into being.
/// </remarks>
internal sealed class AwsAccounts
{
    private readonly ConcurrentDictionary<string, InMemoryAwsCloud> _clouds = new(StringComparer.Ordinal);

    /// <summary>
    /// The lock all the accounts' IAM stores share (<see cref="Iam.IamStore.Gate"/>), because a policy of one account
    /// names users and roles of another. Two locks would be taken in either order.
    /// </summary>
    public object IamGate { get; } = new();

    public ICollection<string> Ids => _clouds.Keys;

    /// <summary>The account's cloud; <see langword="null"/> when there is no such account.</summary>
    public InMemoryAwsCloud? Find(string accountId) => _clouds.TryGetValue(accountId, out var cloud) ? cloud : null;

    public InMemoryAwsCloud GetOrAdd(string accountId, Func<string, InMemoryAwsCloud> create) => _clouds.GetOrAdd(accountId, create);
}
