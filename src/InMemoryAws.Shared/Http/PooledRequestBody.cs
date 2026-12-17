#if !ASPNETCORE
using System.Buffers;

namespace InMemoryAws.Http;

/// <summary>
/// The body of a request the library intercepts, copied once into a buffer rented from
/// <see cref="ArrayPool{T}"/>, which <see cref="Dispose"/> returns.
/// </summary>
internal readonly struct PooledRequestBody : IDisposable
{
    private const int UnknownLengthCapacity = 4096;

    private readonly byte[]? _buffer;
    private readonly int _length;

    private PooledRequestBody(byte[] buffer, int length)
    {
        _buffer = buffer;
        _length = length;
    }

    public ReadOnlyMemory<byte> Memory => _buffer is null ? ReadOnlyMemory<byte>.Empty : _buffer.AsMemory(0, _length);

    public static ValueTask<PooledRequestBody> ReadAsync(HttpContent? content, CancellationToken cancellationToken)
    {
        if (content is null)
        {
            return default;
        }

#if NET
        if (content is ByteArrayContent)
        {
#pragma warning disable CA1849 // ByteArrayContent is already buffered in memory, so ReadAsStream never blocks on I/O.
            using var syncStream = content.ReadAsStream(cancellationToken);
#pragma warning restore CA1849
            return new ValueTask<PooledRequestBody>(ReadFromSyncStream(syncStream, content.Headers.ContentLength));
        }
#endif

        return ReadAsyncSlow(content, cancellationToken);
    }

#if NET
    private static PooledRequestBody ReadFromSyncStream(Stream stream, long? declared)
    {
        if (stream is MemoryStream ms && ms.TryGetBuffer(out var segment))
        {
            var len = segment.Count;
            if (len == 0)
            {
                return default;
            }

            var rented = ArrayPool<byte>.Shared.Rent(len);
            Buffer.BlockCopy(segment.Array!, segment.Offset, rented, 0, len);
            return new PooledRequestBody(rented, len);
        }

        var buffer = ArrayPool<byte>.Shared.Rent(declared is >= 0 and < int.MaxValue ? (int)declared.Value + 1 : UnknownLengthCapacity);
        var length = 0;
        try
        {
            while (true)
            {
                if (length == buffer.Length)
                {
                    var larger = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
                    Buffer.BlockCopy(buffer, 0, larger, 0, length);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = larger;
                }

                var read = stream.Read(buffer.AsSpan(length));
                if (read == 0)
                {
                    return new PooledRequestBody(buffer, length);
                }

                length += read;
            }
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(buffer);
            throw;
        }
    }
#endif

    private static async ValueTask<PooledRequestBody> ReadAsyncSlow(HttpContent content, CancellationToken cancellationToken)
    {
        var declared = content.Headers.ContentLength;
#if NET
        using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
#else
        using var stream = await content.ReadAsStreamAsync().ConfigureAwait(false);
#endif
        // Rent room for one byte more than declared, so the read that finds the end needs no new buffer.
        var buffer = ArrayPool<byte>.Shared.Rent(declared is >= 0 and < int.MaxValue ? (int)declared.Value + 1 : UnknownLengthCapacity);
        var length = 0;
        try
        {
            while (true)
            {
                if (length == buffer.Length)
                {
                    var larger = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
                    Buffer.BlockCopy(buffer, 0, larger, 0, length);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = larger;
                }

#if NET
                var read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
#else
                var read = await stream.ReadAsync(buffer, length, buffer.Length - length, cancellationToken).ConfigureAwait(false);
#endif
                if (read == 0)
                {
                    return new PooledRequestBody(buffer, length);
                }

                length += read;
            }
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(buffer);
            throw;
        }
    }

    public void Dispose()
    {
        if (_buffer is not null)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
        }
    }
}
#endif
