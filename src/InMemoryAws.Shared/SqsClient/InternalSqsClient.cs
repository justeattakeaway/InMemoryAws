#pragma warning disable CS8600, CS8601, CS8602, CS8604, CS8619 // Nullable reference warnings - internal POCOs use nullable properties but values are set at runtime

using System.Collections.Concurrent;
using System.Net;
using InMemoryAws.Sqs.Model;

namespace InMemoryAws;

internal sealed partial class InternalSqsClient
{
    private readonly InMemoryAwsCloud _cloud;

    /// <summary>The region this client serves: it sees, creates and wires only this region's queues.</summary>
    private readonly string _region;

    private readonly AwsRegionResources _resources;

    private const int MaxMessageSize = 1_048_576; // 1MB

    /// <param name="cloud">The cloud holding the queues.</param>
    /// <param name="region">
    /// The region the request was made in; <see langword="null"/> for the cloud's
    /// <see cref="InMemoryAwsCloud.CurrentRegion"/>.
    /// </param>
    internal InternalSqsClient(InMemoryAwsCloud cloud, string? region = null)
    {
        _cloud = cloud;
        _resources = cloud.Region(region);
        _region = _resources.Region;
    }

    /// <summary>The queues in this client's region, keyed by name.</summary>
    private ConcurrentDictionary<string, SqsQueueResource> Queues => _resources.Queues;

    /// <summary>The queue an ARN names, if it is one of this region's queues.</summary>
    private SqsQueueResource? FindQueueByArn(string? arn) =>
        _cloud.TryGetQueueByArn(arn, out var queue) && string.Equals(queue.Region, _region, StringComparison.Ordinal)
            ? queue
            : null;

    /// <summary>
    /// The queue name a QueueUrl ends with. Before it comes the account id, which must be the cloud's: SQS
    /// refuses any other as an address the endpoint does not serve. Its host is not looked at, and a bare queue
    /// name will do. A queue ARN is no address at all, and is refused naming itself.
    /// </summary>
    private string GetQueueNameFromUrl(string queueUrl)
    {
        if (queueUrl.StartsWith("arn:", StringComparison.Ordinal))
        {
            throw InvalidAddress(queueUrl);
        }

        var path = queueUrl.AsSpan();
        var endpointLength = 0;
        var scheme = queueUrl.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            var host = scheme + "://".Length;
            var end = queueUrl.IndexOf('/', host);
            endpointLength = end < 0 ? queueUrl.Length : end;
            path = path.Slice(endpointLength);
        }

        // A path starts at the root of the endpoint; anything else may start with a host.
        var rooted = path.Length > 0 && path[0] == '/';
        if (rooted)
        {
            path = path.Slice(1);
        }

        // One trailing slash addresses the same queue.
        if (path.Length > 0 && path[path.Length - 1] == '/')
        {
            path = path.Slice(0, path.Length - 1);
        }

        var lastSlash = path.LastIndexOf('/');
        if (lastSlash < 0)
        {
            return path.Length == queueUrl.Length ? queueUrl : path.ToString();
        }

        var owner = path.Slice(0, lastSlash);
        var ownerStart = owner.LastIndexOf('/');
        var account = owner.Slice(ownerStart + 1);
        if (!IsNumber(account))
        {
            // A path segment after the account id and the queue name addresses no queue.
            if (ownerStart >= 0)
            {
                var before = owner.Slice(0, ownerStart);
                if (IsNumber(before.Slice(before.LastIndexOf('/') + 1)))
                {
                    throw new InternalQueueDoesNotExistException();
                }
            }

            if (rooted && ownerStart < 0)
            {
                throw InvalidEndpointAddress();
            }
        }
        else if (!account.SequenceEqual(_cloud.CurrentAccountId.AsSpan()))
        {
            throw InvalidEndpointAddress();
        }

        return path.Slice(lastSlash + 1).ToString();

        // The endpoint the QueueUrl names, or for a path the one the request was sent to.
        AwsServiceException InvalidEndpointAddress() => InvalidAddress((endpointLength > 0
            ? queueUrl.Substring(0, endpointLength)
            : Caller?.Endpoint ?? _cloud.ServiceUrl?.ToString().TrimEnd('/') ?? $"https://sqs.{_region}.amazonaws.com") + "/");

        static AwsServiceException InvalidAddress(string address) => new($"The address {address} is not valid for this endpoint.")
        {
            ErrorCode = "InvalidAddress",
            StatusCode = HttpStatusCode.NotFound,
        };

        static bool IsNumber(ReadOnlySpan<char> segment)
        {
            foreach (var c in segment)
            {
                if (c is not (>= '0' and <= '9'))
                {
                    return false;
                }
            }

            return segment.Length > 0;
        }
    }

    private static string GetQueueNameFromArn(string queueArn)
    {
        var indexOfLastColon = queueArn.LastIndexOf(':');
        if (indexOfLastColon == -1)
        {
            throw new ArgumentException("ARN malformed", nameof(queueArn));
        }
        return queueArn[(indexOfLastColon+1) ..];
    }
}
