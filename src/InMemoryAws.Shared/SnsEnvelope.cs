#if NET8_0_OR_GREATER
using System.Buffers;
#endif
using InMemoryAws.Sns.Model;

namespace InMemoryAws;

/// <summary>
/// Writes the JSON documents SNS delivers (a <c>Notification</c>, a <c>SubscriptionConfirmation</c>)
/// byte for byte as SNS lays them out, signed as SNS signs them.
/// See https://docs.aws.amazon.com/sns/latest/dg/sns-message-and-json-formats.html
/// </summary>
/// <remarks>
/// SNS pretty-prints: one <c>"Key" : value</c> line per member, indented two spaces, in a fixed
/// member order, with each message attribute on one compact line. Strings are written with only
/// the escapes JSON requires, so non-ASCII text arrives as UTF-8 rather than <c>\u</c> escapes.
/// </remarks>
internal static class SnsEnvelope
{
    /// <summary>The <c>SignatureVersion</c> of a topic that hasn't set one: SHA1withRSA.</summary>
    public const string DefaultSignatureVersion = "1";

    /// <summary>The <c>Signature</c> and <c>SigningCertURL</c> where no signing certificate can be built (netstandard2.0).</summary>
    private const string Placeholder = "EXAMPLE";

#if NET8_0_OR_GREATER
    private static readonly SearchValues<char> JsonEscapeChars = SearchValues.Create(
        "\0\x01\x02\x03\x04\x05\x06\x07\x08\x09\x0A\x0B\x0C\x0D\x0E\x0F\x10\x11\x12\x13\x14\x15\x16\x17\x18\x19\x1A\x1B\x1C\x1D\x1E\x1F\"\\");
#endif

    /// <summary>
    /// A <c>Notification</c>: Type, MessageId, SequenceNumber (from a FIFO topic), TopicArn, Subject
    /// (when given), Message, Timestamp, SignatureVersion, Signature, SigningCertURL, UnsubscribeURL,
    /// Replayed (for a copy an archive replay delivers), then MessageAttributes (when any).
    /// </summary>
    public static string Notification(
        InMemoryAwsCloud cloud,
        string signatureVersion,
        string messageId,
        string? sequenceNumber,
        string topicArn,
        string? subject,
        string message,
        string unsubscribeUrl,
        Dictionary<string, MessageAttributeValue>? attributes,
        SnsNotificationStamp stamp,
        bool replayed = false)
    {
        var timestamp = stamp.Timestamp(cloud);
        var signed = stamp.Signature(
            signatureVersion,
            message,
            () => SignNotification(cloud, signatureVersion, message, messageId, subject, timestamp, topicArn));

        var capacity = 640 + message.Length + topicArn.Length + unsubscribeUrl.Length + (subject?.Length ?? 0);
        var json = new StringBuilder(capacity);
        json.Append("{\n");
        AppendMember(json, "Type", "Notification", first: true);
        AppendMember(json, "MessageId", messageId);
        if (sequenceNumber is not null)
        {
            AppendMember(json, "SequenceNumber", sequenceNumber);
        }

        AppendMember(json, "TopicArn", topicArn);
        if (subject is not null)
        {
            AppendMember(json, "Subject", subject);
        }

        AppendMember(json, "Message", message);
        AppendMember(json, "Timestamp", timestamp);
        AppendMember(json, "SignatureVersion", signatureVersion);
        AppendMember(json, "Signature", signed.Signature);
        AppendMember(json, "SigningCertURL", signed.CertificateUrl);
        AppendMember(json, "UnsubscribeURL", unsubscribeUrl);
        if (replayed)
        {
            // Not signed: an archive replay marks its copy without changing what was signed.
            AppendMember(json, "Replayed", "true");
        }

        AppendAttributes(json, attributes);
        return json.Append("\n}").ToString();
    }

    /// <summary>
    /// A <c>SubscriptionConfirmation</c> or <c>UnsubscribeConfirmation</c>: Type, MessageId, Token, TopicArn, Message, SubscribeURL,
    /// Timestamp, SignatureVersion, Signature, SigningCertURL.
    /// </summary>
    public static string Confirmation(
        InMemoryAwsCloud cloud,
        string signatureVersion,
        string type,
        string messageId,
        string token,
        string topicArn,
        string message,
        string subscribeUrl)
    {
        var timestamp = SnsHttpDelivery.Timestamp(cloud);
        var signed = SignConfirmation(cloud, signatureVersion, type, message, messageId, subscribeUrl, timestamp, token, topicArn);

        var capacity = 640 + message.Length + topicArn.Length + subscribeUrl.Length + token.Length;
        var json = new StringBuilder(capacity);
        json.Append("{\n");
        AppendMember(json, "Type", type, first: true);
        AppendMember(json, "MessageId", messageId);
        AppendMember(json, "Token", token);
        AppendMember(json, "TopicArn", topicArn);
        AppendMember(json, "Message", message);
        AppendMember(json, "SubscribeURL", subscribeUrl);
        AppendMember(json, "Timestamp", timestamp);
        AppendMember(json, "SignatureVersion", signatureVersion);
        AppendMember(json, "Signature", signed.Signature);
        AppendMember(json, "SigningCertURL", signed.CertificateUrl);

        return json.Append("\n}").ToString();
    }

    private static (string Signature, string CertificateUrl) SignNotification(
        InMemoryAwsCloud cloud,
        string signatureVersion,
        string message,
        string messageId,
        string? subject,
        string timestamp,
        string topicArn)
    {
        var certificate = SnsSigningCertificate.Current;
        if (certificate is null)
        {
            return (Placeholder, Placeholder);
        }

        // Fixed alphabetical order of SNS signed notification keys: Message, MessageId, [Subject], Timestamp, TopicArn, Type.
        var canonical = new StringBuilder(128 + message.Length + messageId.Length + (subject?.Length ?? 0) + timestamp.Length + topicArn.Length);
        canonical.Append("Message\n").Append(message).Append('\n')
            .Append("MessageId\n").Append(messageId).Append('\n');
        if (subject is not null)
        {
            canonical.Append("Subject\n").Append(subject).Append('\n');
        }

        canonical.Append("Timestamp\n").Append(timestamp).Append('\n')
            .Append("TopicArn\n").Append(topicArn).Append('\n')
            .Append("Type\nNotification\n");

        return (certificate.Sign(canonical.ToString(), signatureVersion) ?? Placeholder,
            SnsHttpDelivery.SigningCertUrl(cloud, certificate, topicArn));
    }

    private static (string Signature, string CertificateUrl) SignConfirmation(
        InMemoryAwsCloud cloud,
        string signatureVersion,
        string type,
        string message,
        string messageId,
        string subscribeUrl,
        string timestamp,
        string token,
        string topicArn)
    {
        var certificate = SnsSigningCertificate.Current;
        if (certificate is null)
        {
            return (Placeholder, Placeholder);
        }

        // Fixed alphabetical order: Message, MessageId, SubscribeURL, Timestamp, Token, TopicArn, Type.
        var canonical = new StringBuilder(160 + message.Length + messageId.Length + subscribeUrl.Length + timestamp.Length + token.Length + topicArn.Length);
        canonical.Append("Message\n").Append(message).Append('\n')
            .Append("MessageId\n").Append(messageId).Append('\n')
            .Append("SubscribeURL\n").Append(subscribeUrl).Append('\n')
            .Append("Timestamp\n").Append(timestamp).Append('\n')
            .Append("Token\n").Append(token).Append('\n')
            .Append("TopicArn\n").Append(topicArn).Append('\n')
            .Append("Type\n").Append(type).Append('\n');

        return (certificate.Sign(canonical.ToString(), signatureVersion) ?? Placeholder,
            SnsHttpDelivery.SigningCertUrl(cloud, certificate, topicArn));
    }

    private static void AppendMember(StringBuilder json, string key, string value, bool first = false)
    {
        if (!first)
        {
            json.Append(",\n");
        }

        json.Append("  \"").Append(key).Append("\" : ");
        AppendString(json, value);
    }

    private static void AppendAttributes(StringBuilder json, Dictionary<string, MessageAttributeValue>? attributes)
    {
        if (attributes is not { Count: > 0 })
        {
            return;
        }

        json.Append(",\n  \"MessageAttributes\" : {\n");
        var first = true;
        foreach (var (name, value) in attributes)
        {
            if (!first)
            {
                json.Append(",\n");
            }

            first = false;
            json.Append("    ");
            AppendString(json, name);
            json.Append(" : {\"Type\":");
            AppendString(json, value.DataType ?? string.Empty);
            json.Append(",\"Value\":");
            AppendString(json, value.StringValue ?? Convert.ToBase64String(value.BinaryValue?.ToArray() ?? []));
            json.Append('}');
        }

        json.Append("\n  }");
    }

    /// <summary>A JSON string literal, escaping only the quote, the backslash and control characters.</summary>
    private static void AppendString(StringBuilder json, string value)
    {
        json.Append('"');
        var span = value.AsSpan();
        while (!span.IsEmpty)
        {
            var idx = IndexOfEscapeChar(span);
            if (idx < 0)
            {
                json.Append(span);
                break;
            }

            if (idx > 0)
            {
                json.Append(span.Slice(0, idx));
            }

            var c = span[idx];
            switch (c)
            {
                case '"':
                    json.Append("\\\"");
                    break;
                case '\\':
                    json.Append("\\\\");
                    break;
                case '\b':
                    json.Append("\\b");
                    break;
                case '\f':
                    json.Append("\\f");
                    break;
                case '\n':
                    json.Append("\\n");
                    break;
                case '\r':
                    json.Append("\\r");
                    break;
                case '\t':
                    json.Append("\\t");
                    break;
                default:
                    json.Append("\\u00").Append(((int)c).ToString("X2", NumberFormatInfo.InvariantInfo));
                    break;
            }

            span = span.Slice(idx + 1);
        }

        json.Append('"');
    }

    private static int IndexOfEscapeChar(ReadOnlySpan<char> span)
    {
#if NET8_0_OR_GREATER
        return span.IndexOfAny(JsonEscapeChars);
#else
        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if (c < ' ' || c == '"' || c == '\\')
            {
                return i;
            }
        }

        return -1;
#endif
    }
}

/// <summary>
/// The Timestamp and signatures of one published message. Every subscription's envelope signs the
/// same members (the UnsubscribeURL, the only one that differs, isn't signed), so a message is
/// stamped once, and signed once per signature version and body, however many subscriptions get it.
/// </summary>
internal sealed class SnsNotificationStamp
{
    private readonly object _gate = new();
    private Dictionary<(string Version, string Body), (string Signature, string CertificateUrl)>? _moreSignatures;
    private string? _firstVersion;
    private string? _firstBody;
    private (string Signature, string CertificateUrl) _firstSigned;
    private string? _timestamp;

    /// <summary>The message's Timestamp: when it was first written into an envelope.</summary>
    public string Timestamp(InMemoryAwsCloud cloud)
    {
        lock (_gate)
        {
            return _timestamp ??= SnsHttpDelivery.Timestamp(cloud);
        }
    }

    /// <summary>
    /// The signature of the message with this <paramref name="body"/> (a <c>MessageStructure=json</c>
    /// message has one per protocol) under <paramref name="signatureVersion"/>, made by
    /// <paramref name="sign"/> the first time it is needed.
    /// </summary>
    public (string Signature, string CertificateUrl) Signature(
        string signatureVersion, string body, Func<(string Signature, string CertificateUrl)> sign)
    {
        lock (_gate)
        {
            if (_firstVersion is null)
            {
                _firstSigned = sign();
                _firstVersion = signatureVersion;
                _firstBody = body;
                return _firstSigned;
            }

            if (string.Equals(_firstVersion, signatureVersion, StringComparison.Ordinal)
                && string.Equals(_firstBody, body, StringComparison.Ordinal))
            {
                return _firstSigned;
            }

            _moreSignatures ??= [];
            if (!_moreSignatures.TryGetValue((signatureVersion, body), out var signed))
            {
                signed = sign();
                _moreSignatures[(signatureVersion, body)] = signed;
            }

            return signed;
        }
    }
}
