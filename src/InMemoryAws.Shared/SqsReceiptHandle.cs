using System.Buffers;
using System.Buffers.Text;

namespace InMemoryAws;

/// <summary>
/// The receipt handles a queue hands out with each received message. A handle names the queue (by
/// ARN and <see cref="SqsQueueResource.Incarnation"/>), the message and when it was received, so a
/// queue can tell its own handles from another queue's, or from a deleted predecessor's.
/// </summary>
internal static class SqsReceiptHandle
{
    /// <summary>The length of a queue's <see cref="SqsQueueResource.Incarnation"/>, the last field of a handle.</summary>
    private const int IncarnationLength = 32;

    public static string Create(SqsQueueResource queue, string messageId, DateTimeOffset receivedAt)
    {
        var guid = Guid.NewGuid();
        var receivedSeconds = receivedAt.ToUnixTimeMilliseconds() / 1000.0;
        var queueArn = queue.Arn;
        var incarnation = queue.Incarnation;

        // 36 (guid) + 1 + arn + 1 + msgId + 1 + 32 (double) + 1 + 32 (incarnation)
        var maxBytes = 128 + Encoding.UTF8.GetMaxByteCount(queueArn.Length) + Encoding.UTF8.GetMaxByteCount(messageId.Length) + incarnation.Length;
        byte[]? rented = null;
        Span<byte> buffer = maxBytes <= 512
            ? stackalloc byte[512]
            : (rented = ArrayPool<byte>.Shared.Rent(maxBytes));

        try
        {
            var pos = 0;
            Utf8Formatter.TryFormat(guid, buffer.Slice(pos), out var guidBytes);
            pos += guidBytes;
            buffer[pos++] = (byte)' ';

            pos += Encoding.UTF8.GetBytes(queueArn.AsSpan(), buffer.Slice(pos));
            buffer[pos++] = (byte)' ';

            pos += Encoding.UTF8.GetBytes(messageId.AsSpan(), buffer.Slice(pos));
            buffer[pos++] = (byte)' ';

            Utf8Formatter.TryFormat(receivedSeconds, buffer.Slice(pos), out var secBytes);
            pos += secBytes;
            buffer[pos++] = (byte)' ';

            pos += Encoding.UTF8.GetBytes(incarnation.AsSpan(), buffer.Slice(pos));

#if NET
            return Convert.ToBase64String(buffer.Slice(0, pos));
#else
            return Convert.ToBase64String(buffer.Slice(0, pos).ToArray());
#endif
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    private static string Encode(string guid, string queueArn, string messageId, string receivedSeconds, string incarnation) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{guid} {queueArn} {messageId} {receivedSeconds} {incarnation}"));

    /// <summary>
    /// Reads a handle made by <see cref="Create"/>. As on SQS, characters appended to a handle are
    /// ignored, so the handle as issued (<see cref="Parsed.Issued"/>) names the message.
    /// </summary>
    /// <returns>
    /// <see cref="SqsReceiptHandleSyntax.NotAHandle"/> for text with characters no handle has,
    /// <see cref="SqsReceiptHandleSyntax.Malformed"/> for text that could be a handle but isn't one.
    /// </returns>
    public static SqsReceiptHandleSyntax TryParse(string receiptHandle, out Parsed handle)
    {
        handle = default;
        if (receiptHandle.Length == 0 || !AllBase64Characters(receiptHandle))
        {
            return SqsReceiptHandleSyntax.NotAHandle;
        }

        // The issued handle ends at its padding, or else at a whole base64 group.
        var padding = receiptHandle.IndexOf('=', StringComparison.Ordinal);
        var end = padding >= 0
            ? Math.Min(receiptHandle.Length, (padding / 4 + 1) * 4)
            : receiptHandle.Length - receiptHandle.Length % 4;
        if (!TryDecode(receiptHandle.AsSpan(0, end), out var decoded)
            || decoded.Split([' '], 5) is not [var guid, var arn, var id, var receivedSeconds, var rest]
            || rest.Length < IncarnationLength
            || !double.TryParse(receivedSeconds, NumberStyles.Float, NumberFormatInfo.InvariantInfo, out var seconds))
        {
            return SqsReceiptHandleSyntax.Malformed;
        }

        var incarnation = rest.Substring(0, IncarnationLength);
        var issued = Encode(guid, arn, id, receivedSeconds, incarnation);
        if (!receiptHandle.StartsWith(issued, StringComparison.Ordinal))
        {
            return SqsReceiptHandleSyntax.Malformed;
        }

        handle = new Parsed(issued, arn, id, DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(seconds * 1000)), incarnation);
        return SqsReceiptHandleSyntax.Valid;
    }

    private static bool AllBase64Characters(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (!IsBase64Character(value[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsBase64Character(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '+' or '/' or '=';

    private static bool TryDecode(ReadOnlySpan<char> base64, out string decoded)
    {
        decoded = string.Empty;
#if NETSTANDARD2_0
        byte[] buffer;
        try
        {
            buffer = Convert.FromBase64String(base64.ToString());
        }
        catch (FormatException)
        {
            return false;
        }
        decoded = Encoding.UTF8.GetString(buffer);
#else
        var bufferLength = base64.Length * 3 / 4;
        var buffer = bufferLength <= 1024 ? stackalloc byte[bufferLength] : new byte[bufferLength];
        if (!Convert.TryFromBase64Chars(base64, buffer, out var written))
        {
            return false;
        }
        decoded = Encoding.UTF8.GetString(buffer[..written]);
#endif
        return true;
    }

    /// <summary>A handle's fields: the handle as issued, the queue's ARN and incarnation, the message and when it was received.</summary>
    public readonly record struct Parsed(string Issued, string QueueArn, string MessageId, DateTimeOffset ReceivedAt, string Incarnation);
}

/// <summary>How a receipt handle reads (see <see cref="SqsReceiptHandle.TryParse"/>).</summary>
internal enum SqsReceiptHandleSyntax
{
    Valid,

    /// <summary>Characters no handle has: SQS answers "The input receipt handle is invalid."</summary>
    NotAHandle,

    /// <summary>Text shaped like a handle that isn't one: SQS quotes it as "not a valid receipt handle".</summary>
    Malformed,
}

/// <summary>What became of a delete or visibility change made with a receipt handle, as SQS answers it.</summary>
internal enum SqsReceiptHandleOutcome
{
    /// <summary>Done, or (for a delete) nothing left to do: the message had already left the queue.</summary>
    Done,

    /// <summary>The message has been received again since, under a newer handle (refused as expired).</summary>
    Expired,

    /// <summary>A visibility change for a message that has left the queue (deleted, expired, moved).</summary>
    MessageNotAvailable,

    /// <summary>A visibility change that would keep the message in flight past 12 hours from its receive.</summary>
    VisibilityCapExceeded,

    /// <summary>A well-formed handle another queue handed out.</summary>
    NotThisQueue,

    /// <summary>A handle from an earlier queue of the same name, since deleted.</summary>
    QueueDeleted,

    /// <summary>Not a receipt handle.</summary>
    Invalid,

    /// <summary>Shaped like a receipt handle, but not one.</summary>
    Malformed,
}
