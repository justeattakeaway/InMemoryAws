#pragma warning disable CS8600, CS8601, CS8602, CS8604 // Nullable reference warnings - internal POCOs use nullable properties but values are set at runtime

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using InMemoryAws.Sns.Model;
using Message = InMemoryAws.Sqs.Model.Message;
using SqsMessageAttributeValue = InMemoryAws.Sqs.Model.MessageAttributeValue;

namespace InMemoryAws;

/// <summary>
/// A topic's fan-out: hands a published message to each of the topic's confirmed subscriptions.
/// Applies each subscription's filter policy, delivers to SQS queues synchronously and to HTTP/S
/// endpoints in the background (with retries per the delivery policy), and dead-letters messages
/// that can't be delivered when the subscription has a redrive policy. Part of
/// <see cref="SnsTopicResource"/>'s implementation: the topic builds one when it is created and
/// reaches it through its own publish and replay methods.
/// </summary>
internal sealed partial class SnsFanOut
{
    private readonly SnsTopicResource _topic;
    private readonly InMemoryAwsCloud _cloud;

    public SnsFanOut(SnsTopicResource topic, InMemoryAwsCloud cloud)
    {
        _topic = topic;
        _cloud = cloud;
    }

    /// <summary>
    /// A published message, independent of whether it came from Publish or PublishBatch. On a FIFO
    /// topic, <see cref="SequenceNumber"/> and <see cref="DeduplicationId"/> are the ones the topic
    /// assigned and deduplicated it by.
    /// </summary>
    internal sealed record OutboundMessage(
        string MessageId,
        string TopicArn,
        string? Subject,
        string Body,
        string? MessageStructure,
        Dictionary<string, MessageAttributeValue>? Attributes,
        string? MessageGroupId,
        string? DeduplicationId,
        string? SequenceNumber = null)
    {
        private SnsNotificationStamp? _stamp;

        /// <summary>
        /// The message's envelope Timestamp and signatures, shared by every subscription (and every
        /// copy <c>with</c> makes of the message, such as a FIFO topic's sequenced one), created
        /// lazily only when an envelope is actually built.
        /// </summary>
        public SnsNotificationStamp Stamp => _stamp ?? LazyInitializer.EnsureInitialized(ref _stamp, static () => new SnsNotificationStamp())!;

        /// <summary>Whether this is a copy an archive replay delivers: its envelope says <c>"Replayed": "true"</c>.</summary>
        public bool Replayed { get; init; }

        /// <summary>The X-Ray trace header SQS subscribers receive as <c>AWSTraceHeader</c>, if any.</summary>
        public string? TraceHeader { get; init; }
    }

    public PublishResponse Execute(PublishRequest request, string? traceHeader = null)
    {
        if (_topic.Fifo is null && _topic.FanOutSubscriptions.Count == 0)
        {
            return new PublishResponse
            {
                MessageId = Guid.NewGuid().ToString(),
            }.SetCommonProperties();
        }

        var (messageId, sequenceNumber) = Publish(new OutboundMessage(
            Guid.NewGuid().ToString(),
            _topic.Arn,
            request.Subject,
            request.Message,
            request.MessageStructure,
            request.MessageAttributes,
            request.MessageGroupId,
            request.MessageDeduplicationId) { TraceHeader = traceHeader });

        return new PublishResponse
        {
            MessageId = messageId,
            SequenceNumber = sequenceNumber
        }.SetCommonProperties();
    }

    public PublishBatchResponse ExecuteBatch(PublishBatchRequest request, string? traceHeader = null)
    {
        var response = new PublishBatchResponse
        {
            Successful = [],
            Failed = []
        };

        foreach (var entry in request.PublishBatchRequestEntries)
        {
            try
            {
                var (messageId, sequenceNumber) = Publish(new OutboundMessage(
                    Guid.NewGuid().ToString(),
                    request.TopicArn,
                    entry.Subject,
                    entry.Message,
                    entry.MessageStructure,
                    entry.MessageAttributes,
                    entry.MessageGroupId,
                    entry.MessageDeduplicationId) { TraceHeader = traceHeader });

                response.Successful.Add(new PublishBatchResultEntry
                {
                    Id = entry.Id,
                    MessageId = messageId,
                    SequenceNumber = sequenceNumber
                });
            }
#pragma warning disable CA1031
            catch (Exception ex)
#pragma warning restore CA1031
            {
                response.Failed.Add(new BatchResultErrorEntry
                {
                    Id = entry.Id,
                    Code = "InternalError",
                    Message = ex.Message,
                    SenderFault = false
                });
            }
        }

        return response.SetCommonProperties();
    }

    /// <summary>
    /// Publishes one message, returning the <c>MessageId</c> and (on a FIFO topic) the
    /// <c>SequenceNumber</c> to report for it.
    /// </summary>
    private (string MessageId, string? SequenceNumber) Publish(OutboundMessage message)
    {
        if (_topic.Fifo is { } fifo)
        {
            return PublishToFifoTopic(fifo, message);
        }

        Deliver(message);
        return (message.MessageId, null);
    }

    /// <summary>
    /// Delivers to the subscriptions the topic fans out to at this moment. On a FIFO topic the caller
    /// holds the topic's FIFO gate, which subscription changes also take, so the set can't change
    /// mid-message.
    /// </summary>
    private void Deliver(OutboundMessage message)
    {
        JsonPatternMatcher.FlattenedDocument? cachedAttributes = null;
        foreach (var subscription in _topic.FanOutSubscriptions)
        {
            DeliverTo(subscription, message, ref cachedAttributes);
        }
    }

    private void DeliverTo(SnsSubscription subscription, OutboundMessage published)
    {
        JsonPatternMatcher.FlattenedDocument? cachedAttributes = null;
        DeliverTo(subscription, published, ref cachedAttributes);
    }

    private void DeliverTo(SnsSubscription subscription, OutboundMessage published, ref JsonPatternMatcher.FlattenedDocument? cachedAttributes)
    {
        // With MessageStructure=json each protocol has its own body; ensure the shared stamp is initialized before copying.
        var message = published;
        if (published.MessageStructure is not null)
        {
            if (!subscription.Raw)
            {
                _ = published.Stamp;
            }

            message = published with { Body = SnsMessageStructure.Parse(published.Body, published.MessageStructure).BodyFor(subscription.Protocol) };
        }
        if (!SnsFilterPolicy.Matches(subscription, message.Body, message.Attributes, ref cachedAttributes))
        {
            return;
        }

        if (subscription.IsSqs)
        {
            DeliverToSqs(subscription, message);
        }
        else if (subscription.IsHttp)
        {
            DeliverToHttp(subscription, message);
        }
    }
}
