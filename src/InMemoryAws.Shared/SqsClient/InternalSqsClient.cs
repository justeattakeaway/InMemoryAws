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
        var span = queueUrl.AsSpan();
        if (span.Length > 0 && span[span.Length - 1] == '/')
        {
            span = span.Slice(0, span.Length - 1);
        }

        // Path-only QueueUrl: first segment after leading '/' must be digits when there are > 2 segments.
        if (queueUrl.StartsWith('/'))
        {
            var secondSlash = span.Slice(1).IndexOf('/');
            if (secondSlash >= 0)
            {
                var firstSegment = span.Slice(1, secondSlash);
                if (!IsAccountIdSegment(firstSegment))
                {
                    var endpoint = Caller?.Endpoint ?? _cloud.ServiceUrl?.ToString().TrimEnd('/') ?? $"https://sqs.{_region}.amazonaws.com";
                    throw SqsRequestValidation.Error("InvalidAddress", $"The address {endpoint}/ is not valid for this endpoint.");
                }
            }
        }

        var lastSlash = span.LastIndexOf('/');
        if (lastSlash < 0)
        {
            return span.Length == queueUrl.Length ? queueUrl : span.ToString();
        }

        // A path segment after the account id and the queue name addresses no queue.
        var beforeLast = span.Slice(0, lastSlash);
        var prevSlash = beforeLast.LastIndexOf('/');
        if (prevSlash >= 0)
        {
            var segMinus2 = beforeLast.Slice(prevSlash + 1);
            var beforePrev = beforeLast.Slice(0, prevSlash);
            var prevPrevSlash = beforePrev.LastIndexOf('/');
            var segMinus3 = prevPrevSlash >= 0 ? beforePrev.Slice(prevPrevSlash + 1) : beforePrev;
            if (IsAccountIdSegment(segMinus3) && !IsAccountIdSegment(segMinus2))
            {
                throw new InternalQueueDoesNotExistException();
            }
        }

        return span.Slice(lastSlash + 1).ToString();

        static bool IsAccountIdSegment(ReadOnlySpan<char> segment)
        {
            if (segment.Length == 0)
            {
                return false;
            }

            for (var i = 0; i < segment.Length; i++)
            {
                if (segment[i] is not (>= '0' and <= '9'))
                {
                    return false;
                }
            }

            return true;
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
