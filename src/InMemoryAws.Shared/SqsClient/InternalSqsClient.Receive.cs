#pragma warning disable CS8600, CS8601, CS8602, CS8604, CS8619 // Nullable reference warnings - internal POCOs use nullable properties but values are set at runtime

using InMemoryAws.Sqs.Model;

namespace InMemoryAws;

/// <summary>ReceiveMessage: validation, and trimming each received message to the attributes asked for (the queue receives).</summary>
internal sealed partial class InternalSqsClient
{
    public async Task<ReceiveMessageResponse> ReceiveMessageAsync(ReceiveMessageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var queueName = GetQueueNameFromUrl(request.QueueUrl!);
        if (!Queues.TryGetValue(queueName, out var queue))
        {
            throw new InternalQueueDoesNotExistException();
        }
        Authorize(queue, SqsActionName.ReceiveMessage);

        SqsRequestValidation.ValidateReceive(request, queue.IsFifo);
        cancellationToken.ThrowIfCancellationRequested();

        var requestedSystemAttributes = GetRequestedSystemAttributes(request);
        var includeSystemAttributes = requestedSystemAttributes is { Count: > 0 };
        var includeMessageAttributes = request.MessageAttributeNames is { Count: > 0 };

        // A receive that names no wait time or visibility timeout takes the queue's; an explicit
        // zero is honoured (a short poll, or a message that is visible again immediately).
        var messages = await queue.ReceiveAsync(new SqsQueueResource.ReceiveRequest(
                MaxMessages: request.MaxNumberOfMessages ?? 1,
                VisibilityTimeout: request.VisibilityTimeout is { } visibilityTimeout ? TimeSpan.FromSeconds(visibilityTimeout) : queue.VisibilityTimeout,
                WaitTime: request.WaitTimeSeconds is { } waitTime ? TimeSpan.FromSeconds(waitTime) : queue.ReceiveMessageWaitTime,
                AttemptId: queue.IsFifo ? request.ReceiveRequestAttemptId : null,
                IncludeSystemAttributes: includeSystemAttributes,
                IncludeMessageAttributes: includeMessageAttributes),
            cancellationToken).ConfigureAwait(true);

        foreach (var message in messages)
        {
            FilterSystemAttributes(message, requestedSystemAttributes);
            FilterMessageAttributes(message, request.MessageAttributeNames);
        }

        _cloud.RecordOperation(AwsServiceName.Sqs, SqsActionName.ReceiveMessage, queue.Arn);
        return new ReceiveMessageResponse
        {
            Messages = messages.ToInitializedList(),
        }.SetCommonProperties();
    }

    /// <summary>
    /// The system attributes a receive asked for: <c>MessageSystemAttributeNames</c> together with
    /// the deprecated <c>AttributeNames</c>, which SQS still honours.
    /// </summary>
    private static List<string>? GetRequestedSystemAttributes(ReceiveMessageRequest request)
    {
        if (request.AttributeNames is not { Count: > 0 } legacyNames)
        {
            return request.MessageSystemAttributeNames;
        }

        if (request.MessageSystemAttributeNames is not { Count: > 0 } systemNames)
        {
            return legacyNames;
        }

        return [.. systemNames.Union(legacyNames, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Keeps only the message attributes the receive asked for, as SQS does: none unless named,
    /// all for <c>All</c>, <c>*</c> or <c>.*</c>, names starting with the prefix for <c>prefix.*</c>, and
    /// otherwise exact (case-sensitive) names. The digest covers just the attributes returned.
    /// </summary>
    private static void FilterMessageAttributes(Message message, List<string>? requestedMessageAttributes)
    {
        if (message.MessageAttributes is { Count: > 0 } attributes && requestedMessageAttributes is { Count: > 0 })
        {
            var returnAll = false;
            for (var i = 0; i < requestedMessageAttributes.Count; i++)
            {
                if (requestedMessageAttributes[i] is "All" or ".*" or "*")
                {
                    returnAll = true;
                    break;
                }
            }

            if (returnAll)
            {
                message.MD5OfMessageAttributes ??= SqsMessageAttributeDigest.Compute(attributes);
                return;
            }

            Dictionary<string, MessageAttributeValue>? filtered = null;
            foreach (var pair in attributes)
            {
                for (var i = 0; i < requestedMessageAttributes.Count; i++)
                {
                    if (MatchesAttributeName(requestedMessageAttributes[i], pair.Key))
                    {
                        filtered ??= new Dictionary<string, MessageAttributeValue>(attributes.Count);
                        filtered[pair.Key] = pair.Value;
                        break;
                    }
                }
            }

            message.MessageAttributes = filtered;
            message.MD5OfMessageAttributes = SqsMessageAttributeDigest.Compute(filtered);
            return;
        }

        message.MessageAttributes = null;
        message.MD5OfMessageAttributes = null;

        static bool MatchesAttributeName(string requested, string attributeName) =>
            requested.EndsWith(".*", StringComparison.Ordinal)
                ? attributeName.StartsWith(requested.AsSpan(0, requested.Length - 2), StringComparison.Ordinal)
                : string.Equals(requested, attributeName, StringComparison.Ordinal);
    }

    private static void FilterSystemAttributes(Message message, List<string>? requestedSystemAttributes)
    {
        if (requestedSystemAttributes is null || requestedSystemAttributes.Count == 0)
        {
            message.Attributes = null;
            return;
        }

        for (var i = 0; i < requestedSystemAttributes.Count; i++)
        {
            if (string.Equals(requestedSystemAttributes[i], "All", StringComparison.Ordinal))
            {
                return; // Keep all attributes
            }
        }

        if (message.Attributes is { Count: > 0 })
        {
            List<string>? toRemove = null;
            foreach (var key in message.Attributes.Keys)
            {
                if (!requestedSystemAttributes.Contains(key))
                {
                    (toRemove ??= new List<string>(message.Attributes.Count)).Add(key);
                }
            }

            if (toRemove is not null)
            {
                for (var i = 0; i < toRemove.Count; i++)
                {
                    message.Attributes.Remove(toRemove[i]);
                }
            }
        }
    }
}
