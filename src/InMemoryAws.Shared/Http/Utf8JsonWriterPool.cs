using System.Buffers;
using System.Text.Json;

namespace InMemoryAws.Http;

/// <summary>
/// Thread-local pool for <see cref="Utf8JsonWriter"/> instances so JSON wire responses avoid
/// allocating a new writer and its internal state on every request.
/// </summary>
internal readonly struct PooledUtf8JsonWriter : IDisposable
{
    private static readonly JsonWriterOptions Options = new() { SkipValidation = true };

    [ThreadStatic]
    private static Utf8JsonWriter? t_cached;

    private readonly Utf8JsonWriter _writer;

    private PooledUtf8JsonWriter(Utf8JsonWriter writer) => _writer = writer;

    public Utf8JsonWriter Writer => _writer;

    public static PooledUtf8JsonWriter Rent(IBufferWriter<byte> output)
    {
        var writer = t_cached;
        if (writer is not null)
        {
            t_cached = null;
            writer.Reset(output);
            return new PooledUtf8JsonWriter(writer);
        }

        return new PooledUtf8JsonWriter(new Utf8JsonWriter(output, Options));
    }

    public void Dispose()
    {
        _writer.Reset(NullBufferWriter.Instance);
        t_cached ??= _writer;
    }

    private sealed class NullBufferWriter : IBufferWriter<byte>
    {
        public static readonly NullBufferWriter Instance = new();

        public void Advance(int count) { }

        public Memory<byte> GetMemory(int sizeHint = 0) => Memory<byte>.Empty;

        public Span<byte> GetSpan(int sizeHint = 0) => Span<byte>.Empty;
    }
}
