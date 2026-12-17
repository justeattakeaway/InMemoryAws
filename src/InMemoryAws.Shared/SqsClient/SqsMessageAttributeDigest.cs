using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using InMemoryAws.Sqs.Model;

namespace InMemoryAws;

/// <summary>
/// The MD5 digests SQS reports over message bodies and message attributes
/// (<c>MD5OfMessageBody</c>, <c>MD5OfMessageAttributes</c>, and <c>MD5OfMessageSystemAttributes</c>),
/// computed over SQS's documented canonical encoding so SDK checksum validation accepts them.
/// </summary>
/// <remarks>
/// For each attribute, in ordinal order of name: the name, then the data type, each as a 4-byte
/// big-endian length followed by its UTF-8 bytes; then a transport-type byte (1 for String and
/// Number, 2 for Binary); then the value as a 4-byte big-endian length followed by its bytes.
/// </remarks>
internal static class SqsMessageAttributeDigest
{
    private const byte StringTransportType = 1;
    private const byte BinaryTransportType = 2;

    /// <summary>Lowercase hex MD5 digest of the UTF-8 encoding of <paramref name="text"/>.</summary>
    public static string ComputeMd5Hex(string text)
    {
        var maxBytes = text.Length <= 256
            ? Encoding.UTF8.GetMaxByteCount(text.Length)
            : Encoding.UTF8.GetByteCount(text);

        byte[]? rented = null;
        Span<byte> utf8 = maxBytes <= 1024
            ? stackalloc byte[1024]
            : (rented = ArrayPool<byte>.Shared.Rent(maxBytes));

        try
        {
            var written = Encoding.UTF8.GetBytes(text.AsSpan(), utf8);
            return HashToLowerHex(utf8.Slice(0, written));
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    /// <summary>The digest of <paramref name="attributes"/>, or <see langword="null"/> when there are none.</summary>
    public static string? Compute(Dictionary<string, MessageAttributeValue>? attributes)
    {
        if (attributes is not { Count: > 0 })
        {
            return null;
        }

        var buffer = new StackOrPooledBuffer(stackalloc byte[512]);
        try
        {
            if (attributes.Count == 1)
            {
                foreach (var (name, value) in attributes)
                {
                    Append(ref buffer, name, value.DataType, value.StringValue, value.BinaryValue);
                }
            }
            else
            {
                var entries = ArrayPool<KeyValuePair<string, MessageAttributeValue>>.Shared.Rent(attributes.Count);
                try
                {
                    var count = 0;
                    foreach (var pair in attributes)
                    {
                        entries[count++] = pair;
                    }

                    Array.Sort(entries, 0, count, MessageAttributeKeyComparer.Instance);
                    for (var i = 0; i < count; i++)
                    {
                        var (name, value) = entries[i];
                        Append(ref buffer, name, value.DataType, value.StringValue, value.BinaryValue);
                    }
                }
                finally
                {
                    Array.Clear(entries, 0, attributes.Count);
                    ArrayPool<KeyValuePair<string, MessageAttributeValue>>.Shared.Return(entries);
                }
            }

            return HashToLowerHex(buffer.WrittenSpan);
        }
        finally
        {
            buffer.Dispose();
        }
    }

    /// <summary>The digest of <paramref name="attributes"/>, or <see langword="null"/> when there are none.</summary>
    public static string? Compute(Dictionary<string, MessageSystemAttributeValue>? attributes)
    {
        if (attributes is not { Count: > 0 })
        {
            return null;
        }

        var buffer = new StackOrPooledBuffer(stackalloc byte[512]);
        try
        {
            if (attributes.Count == 1)
            {
                foreach (var (name, value) in attributes)
                {
                    Append(ref buffer, name, value.DataType, value.StringValue, value.BinaryValue);
                }
            }
            else
            {
                var entries = ArrayPool<KeyValuePair<string, MessageSystemAttributeValue>>.Shared.Rent(attributes.Count);
                try
                {
                    var count = 0;
                    foreach (var pair in attributes)
                    {
                        entries[count++] = pair;
                    }

                    Array.Sort(entries, 0, count, MessageSystemAttributeKeyComparer.Instance);
                    for (var i = 0; i < count; i++)
                    {
                        var (name, value) = entries[i];
                        Append(ref buffer, name, value.DataType, value.StringValue, value.BinaryValue);
                    }
                }
                finally
                {
                    Array.Clear(entries, 0, attributes.Count);
                    ArrayPool<KeyValuePair<string, MessageSystemAttributeValue>>.Shared.Return(entries);
                }
            }

            return HashToLowerHex(buffer.WrittenSpan);
        }
        finally
        {
            buffer.Dispose();
        }
    }

    private static void Append(ref StackOrPooledBuffer buffer, string name, string? dataType, string? stringValue, MemoryStream? binaryValue)
    {
        dataType ??= "String";
        WriteLengthPrefixedUtf8(ref buffer, name);
        WriteLengthPrefixedUtf8(ref buffer, dataType);

        if (dataType.StartsWith("Binary", StringComparison.Ordinal))
        {
            buffer.WriteByte(BinaryTransportType);
            if (binaryValue is not null && binaryValue.TryGetBuffer(out var segment))
            {
                WriteLengthPrefixedBytes(ref buffer, segment.Array.AsSpan(segment.Offset, segment.Count));
            }
            else
            {
                WriteLengthPrefixedBytes(ref buffer, binaryValue?.ToArray() ?? []);
            }
        }
        else
        {
            buffer.WriteByte(StringTransportType);
            WriteLengthPrefixedUtf8(ref buffer, stringValue ?? string.Empty);
        }
    }

    private static void WriteLengthPrefixedUtf8(ref StackOrPooledBuffer buffer, string text)
    {
        var maxBytes = text.Length <= 256
            ? Encoding.UTF8.GetMaxByteCount(text.Length)
            : Encoding.UTF8.GetByteCount(text);
        var span = buffer.GetSpan(4 + maxBytes);
        var written = Encoding.UTF8.GetBytes(text.AsSpan(), span.Slice(4));
        BinaryPrimitives.WriteInt32BigEndian(span, written);
        buffer.Advance(4 + written);
    }

    private static void WriteLengthPrefixedBytes(ref StackOrPooledBuffer buffer, ReadOnlySpan<byte> bytes)
    {
        var span = buffer.GetSpan(4 + bytes.Length);
        BinaryPrimitives.WriteInt32BigEndian(span, bytes.Length);
        bytes.CopyTo(span.Slice(4));
        buffer.Advance(4 + bytes.Length);
    }

    private static string HashToLowerHex(ReadOnlySpan<byte> data)
    {
#pragma warning disable CA5351 // MD5 is what the SQS wire protocol specifies.
#if NET
        Span<byte> hash = stackalloc byte[16];
        MD5.TryHashData(data, hash, out _);
#else
        var hash = MD5.HashData(data);
#endif
#pragma warning restore CA5351

        Span<char> hex = stackalloc char[32];
        const string HexChars = "0123456789abcdef";
        for (var i = 0; i < 16; i++)
        {
            var b = hash[i];
            hex[i * 2] = HexChars[b >> 4];
            hex[i * 2 + 1] = HexChars[b & 0xF];
        }

        return hex.ToString();
    }

    private ref struct StackOrPooledBuffer
    {
        private Span<byte> _buffer;
        private byte[]? _rented;
        private int _pos;

        public StackOrPooledBuffer(Span<byte> initialBuffer)
        {
            _buffer = initialBuffer;
            _rented = null;
            _pos = 0;
        }

        public readonly ReadOnlySpan<byte> WrittenSpan => _buffer.Slice(0, _pos);

        public void WriteByte(byte value)
        {
            var span = GetSpan(1);
            span[0] = value;
            _pos++;
        }

        public Span<byte> GetSpan(int sizeHint)
        {
            if (_buffer.Length - _pos < sizeHint)
            {
                Grow(sizeHint);
            }

            return _buffer.Slice(_pos);
        }

        public void Advance(int count) => _pos += count;

        private void Grow(int additional)
        {
            var required = _pos + additional;
            var newSize = Math.Max(required, _buffer.Length * 2);
            var next = ArrayPool<byte>.Shared.Rent(newSize);
            _buffer.Slice(0, _pos).CopyTo(next);
            if (_rented is not null)
            {
                ArrayPool<byte>.Shared.Return(_rented);
            }

            _rented = next;
            _buffer = next;
        }

        public void Dispose()
        {
            if (_rented is not null)
            {
                ArrayPool<byte>.Shared.Return(_rented);
                _rented = null;
            }
        }
    }

    private sealed class MessageAttributeKeyComparer : IComparer<KeyValuePair<string, MessageAttributeValue>>
    {
        public static readonly MessageAttributeKeyComparer Instance = new();

        public int Compare(KeyValuePair<string, MessageAttributeValue> x, KeyValuePair<string, MessageAttributeValue> y) =>
            StringComparer.Ordinal.Compare(x.Key, y.Key);
    }

    private sealed class MessageSystemAttributeKeyComparer : IComparer<KeyValuePair<string, MessageSystemAttributeValue>>
    {
        public static readonly MessageSystemAttributeKeyComparer Instance = new();

        public int Compare(KeyValuePair<string, MessageSystemAttributeValue> x, KeyValuePair<string, MessageSystemAttributeValue> y) =>
            StringComparer.Ordinal.Compare(x.Key, y.Key);
    }
}
