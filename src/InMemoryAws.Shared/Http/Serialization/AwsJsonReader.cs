using System.Buffers;
using System.Text.Json;

namespace InMemoryAws.Http.Serialization;

/// <summary>
/// Reads the members of an AWS JSON-protocol request for the shape-per-method serializers. A member
/// of the wrong JSON type is refused with <c>SerializationException</c>, as AWS's JSON services
/// refuse it, before any validation runs.
/// </summary>
internal static class AwsJsonReader
{
    public static void ExpectObject(ref Utf8JsonReader reader, string shape)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new InternalSerializationException($"Unexpected value type in payload: expected {shape}");
        }
    }

    /// <summary>
    /// A map member, as DynamoDB's service framework reads one: a scalar is an "Unexpected field
    /// type", and an array is refused with no message at all.
    /// </summary>
    public static void ExpectMap(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
                return;
            case JsonTokenType.StartArray:
                throw new InternalSerializationException(string.Empty);
            default:
                throw new InternalSerializationException("Unexpected field type");
        }
    }

    public static void ExpectArray(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new InternalSerializationException("Unexpected value type in payload: expected a list");
        }
    }

    /// <summary>
    /// A string member. Any other JSON value is refused as DynamoDB's Jackson-based reader words it,
    /// naming the token it found; an array gets no message at all.
    /// </summary>
    public static string ReadString(ref Utf8JsonReader reader) => reader.TokenType switch
    {
        JsonTokenType.String => reader.GetString()!,
        JsonTokenType.Number => throw new InternalSerializationException(
            IsInteger(ref reader) ? "NUMBER_VALUE cannot be converted to String" : "DECIMAL_VALUE cannot be converted to String"),
        JsonTokenType.True => throw new InternalSerializationException("TRUE_VALUE cannot be converted to String"),
        JsonTokenType.False => throw new InternalSerializationException("FALSE_VALUE cannot be converted to String"),
        JsonTokenType.StartObject => throw new InternalSerializationException("Start of structure or map found where not expected"),
        _ => throw new InternalSerializationException(string.Empty),
    };

    /// <summary>A number written without a fraction or exponent: Jackson's <c>VALUE_NUMBER_INT</c>.</summary>
    private static bool IsInteger(ref Utf8JsonReader reader)
    {
        var span = reader.HasValueSequence ? reader.ValueSequence.ToArray().AsSpan() : reader.ValueSpan;
        return span.IndexOfAny((byte)'.', (byte)'e', (byte)'E') < 0;
    }

    public static int ReadInt32(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var value)
            ? value
            : throw new InternalSerializationException("Unexpected value type in payload: expected an integer");

    public static long ReadInt64(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out var value)
            ? value
            : throw new InternalSerializationException("Unexpected value type in payload: expected a long");

    public static double ReadDouble(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var value)
            ? value
            : throw new InternalSerializationException("Unexpected value type in payload: expected a number");

    public static bool ReadBoolean(ref Utf8JsonReader reader) => reader.TokenType switch
    {
        JsonTokenType.True => true,
        JsonTokenType.False => false,
        _ => throw new InternalSerializationException("Unexpected value type in payload: expected a boolean"),
    };

    public static DateTime ReadTimestamp(ref Utf8JsonReader reader) =>
        AwsJsonTimestamp.TryRead(ref reader, out var value)
            ? value
            : throw new InternalSerializationException("Unexpected value type in payload: expected a timestamp");

    public static byte[] ReadBlob(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.String && reader.TryGetBytesFromBase64(out var bytes)
            ? bytes
            : throw new InternalSerializationException("Base64 encoded value is invalid");
}
