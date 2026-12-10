#pragma warning disable CS8600, CS8601, CS8602, CS8604, CS8619 // Nullable reference warnings - internal POCOs use nullable properties but values are set at runtime

using System.Collections.Concurrent;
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
    /// The queue name a QueueUrl ends with. A QueueUrl that is only a path is read against the
    /// endpoint the request was sent to, so its first segment must be an account id: SQS refuses
    /// any other as an address the endpoint does not serve. A queue ARN is no address at all, and
    /// is refused naming itself.
    /// </summary>
    private string GetQueueNameFromUrl(string queueUrl)
    {
        if (queueUrl.StartsWith("arn:", StringComparison.Ordinal))
        {
            throw SqsRequestValidation.Error("InvalidAddress", $"The address {queueUrl} is not valid for this endpoint.");
        }

        // One trailing slash addresses the same queue.
        var segments = (queueUrl.EndsWith('/') ? queueUrl.Substring(0, queueUrl.Length - 1) : queueUrl).Split('/');
        if (queueUrl.StartsWith('/')
            && segments.Length > 2
            && (segments[1].Length == 0 || !segments[1].All(c => c is >= '0' and <= '9')))
        {
            var endpoint = Caller?.Endpoint ?? _cloud.ServiceUrl?.ToString().TrimEnd('/') ?? $"https://sqs.{_region}.amazonaws.com";
            throw SqsRequestValidation.Error("InvalidAddress", $"The address {endpoint}/ is not valid for this endpoint.");
        }

        // A path segment after the account id and the queue name addresses no queue.
        if (segments.Length >= 3 && IsAccountIdSegment(segments[segments.Length - 3]) && !IsAccountIdSegment(segments[segments.Length - 2]))
        {
            throw new InternalQueueDoesNotExistException();
        }

        return segments[segments.Length - 1];

        static bool IsAccountIdSegment(string segment) => segment.Length > 0 && segment.All(c => c is >= '0' and <= '9');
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
