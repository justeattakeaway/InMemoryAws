namespace InMemoryAws;

/// <summary>The messages that ask an endpoint to confirm a subscription, or offer to restore one.</summary>
internal sealed partial class SnsFanOut
{
    /// <summary>
    /// Sends the endpoint of <paramref name="subscription"/> the <paramref name="token"/> that confirms it: in an
    /// <c>UnsubscribeConfirmation</c> if it has just been <paramref name="deleted"/>, else a <c>SubscriptionConfirmation</c>. An HTTP/S
    /// endpoint is posted it in the background, and a queue is sent it if its policy lets SNS deliver for the topic.
    /// An email address is sent nothing.
    /// </summary>
    /// <remarks>The message is an envelope even when the subscription asks for raw delivery. Nothing retries it, or dead-letters it.
    /// The subscription may have changed since the caller let go of the gate, so what the message says of it is passed in.</remarks>
    internal void SendConfirmation(SnsSubscription subscription, string token, bool deleted)
    {
        if (!subscription.IsHttp && !subscription.IsSqs)
        {
            return;
        }

        var (type, text) = !deleted
            ? ("SubscriptionConfirmation",
                $"You have chosen to subscribe to the topic {_topic.Arn}.\nTo confirm the subscription, visit the SubscribeURL included in this message.")
            : ("UnsubscribeConfirmation",
                $"You have chosen to deactivate subscription {subscription.SubscriptionArn}.\nTo cancel this operation and restore the subscription, visit the SubscribeURL included in this message.");
        var messageId = Guid.NewGuid().ToString();
        var body = SnsEnvelope.Confirmation(
            _cloud,
            _topic.SignatureVersion ?? SnsEnvelope.DefaultSignatureVersion,
            type,
            messageId,
            token,
            _topic.Arn,
            text,
            SnsHttpDelivery.SubscribeUrl(_cloud, _topic.Arn, token));

        if (subscription.IsHttp)
        {
            _cloud.TrackBackgroundWork(() => SnsHttpDelivery.PostAsync(_cloud, subscription, type, messageId, body, SnsDeliveryPolicy.DefaultContentType, raw: false));
            return;
        }

        // It belongs to no message group of the topic's, so on a FIFO queue it has one of its own.
        SqsServiceDelivery.Deliver(CloudOfQueue(subscription), new SqsServiceDelivery.Request(subscription.EndPoint, SqsServiceDelivery.SnsPrincipal, _topic.Arn, body)
        {
            MessageGroupId = messageId,
            MessageGroupIdForFifoQueuesOnly = true,
            DeduplicationId = messageId,
        });
    }
}
