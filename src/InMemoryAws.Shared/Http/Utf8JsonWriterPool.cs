using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace InMemoryAws.Http;

/// <summary>
/// Thread-local pool for <see cref="Utf8JsonWriter"/> instances so JSON wire responses avoid
/// allocating a new writer and its internal state on every request.
/// </summary>
internal readonly struct PooledUtf8JsonWriter : IDisposable
{
    private static readonly JsonWriterOptions DefaultOptions = new() { SkipValidation = true };
    private static readonly JsonWriterOptions RelaxedOptions = new()
    {
        SkipValidation = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [ThreadStatic]
    private static Utf8JsonWriter? t_cached;

    [ThreadStatic]
    private static Utf8JsonWriter? t_cachedRelaxed;

    private readonly Utf8JsonWriter _writer;
    private readonly bool _relaxed;

    private PooledUtf8JsonWriter(Utf8JsonWriter writer, bool relaxed)
    {
        _writer = writer;
        _relaxed = relaxed;
    }

    public Utf8JsonWriter Writer => _writer;

    public static PooledUtf8JsonWriter Rent(IBufferWriter<byte> output)
    {
        var writer = t_cached;
        if (writer is not null)
        {
            t_cached = null;
            writer.Reset(output);
            return new PooledUtf8JsonWriter(writer, relaxed: false);
        }

        return new PooledUtf8JsonWriter(new Utf8JsonWriter(output, DefaultOptions), relaxed: false);
    }

    /// <summary>
    /// Rents a writer configured with <see cref="JavaScriptEncoder.UnsafeRelaxedJsonEscaping"/>,
    /// used by DynamoDB so strings are written as stored without unnecessary HTML escaping.
    /// </summary>
    public static PooledUtf8JsonWriter RentRelaxed(IBufferWriter<byte> output)
    {
        var writer = t_cachedRelaxed;
        if (writer is not null)
        {
            t_cachedRelaxed = null;
            writer.Reset(output);
            return new PooledUtf8JsonWriter(writer, relaxed: true);
        }

        return new PooledUtf8JsonWriter(new Utf8JsonWriter(output, RelaxedOptions), relaxed: true);
    }

    public void Dispose()
    {
        _writer.Reset(NullBufferWriter.Instance);
        if (_relaxed)
        {
            t_cachedRelaxed ??= _writer;
        }
        else
        {
            t_cached ??= _writer;
        }
    }

    private sealed class NullBufferWriter : IBufferWriter<byte>
    {
        public static readonly NullBufferWriter Instance = new();

        public void Advance(int count) { }

        public Memory<byte> GetMemory(int sizeHint = 0) => Memory<byte>.Empty;

        public Span<byte> GetSpan(int sizeHint = 0) => Span<byte>.Empty;
    }
}
