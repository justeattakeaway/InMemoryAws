using System.Buffers;
using System.Text.Json;
using InMemoryAws.Http;
#if NETSTANDARD2_0
using InMemoryAws.Http.Internal;
#endif

namespace InMemoryAws.DynamoDb;

/// <summary>
/// <c>AttributeValue</c> on the wire: a JSON object with exactly one data type member,
/// <c>{"S": "text"}</c>, <c>{"N": "1.5"}</c>, <c>{"M": {"a": {"BOOL": true}}}</c> and so on.
/// </summary>
internal static class DynamoValueJson
{
    public const string EmptyValueMessage =
        "Supplied AttributeValue is empty, must contain exactly one of the supported datatypes";

    public const string AmbiguousValueMessage =
        "Supplied AttributeValue has more than one datatypes set, must contain exactly one of the supported datatypes";

    private enum AttributeMember : byte
    {
        Unknown,
        S,
        N,
        B,
        SS,
        NS,
        BS,
        M,
        L,
        NULL,
        BOOL,
    }

    /// <summary>
    /// Reads a value as the caller sent it directly from a streaming <see cref="Utf8JsonReader"/>.
    /// A value naming no data type, or more than one, is refused here, as DynamoDB's deserializer
    /// refuses it; every other rule (a number's precision, an empty set) is DynamoDB's to check
    /// where it reads the value.
    /// </summary>
    public static DynamoValue Read(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new InternalSerializationException("Start of structure or map found where not expected");
        }

        DynamoValue? value = null;
        var types = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var member = MatchAttributeMember(ref reader);
            if (!reader.Read())
            {
                throw new InternalSerializationException("Start of structure or map found where not expected");
            }

            if (reader.TokenType == JsonTokenType.Null)
            {
                continue;
            }

            DynamoValue? read;
            switch (member)
            {
                case AttributeMember.S:
                    read = DynamoValue.FromString(ReadString(ref reader));
                    break;
                case AttributeMember.N:
                    read = DynamoValue.FromNumberText(ReadString(ref reader));
                    break;
                case AttributeMember.B:
                    read = DynamoValue.FromBinary(ReadBlob(ref reader));
                    break;
                case AttributeMember.SS:
                    read = DynamoValue.FromStringSet(ReadStringList(ref reader));
                    break;
                case AttributeMember.NS:
                    read = DynamoValue.FromNumberSet(ReadStringList(ref reader));
                    break;
                case AttributeMember.BS:
                    read = DynamoValue.FromBinarySet(ReadBlobList(ref reader));
                    break;
                case AttributeMember.M:
                    read = DynamoValue.FromMap(ReadMap(ref reader));
                    break;
                case AttributeMember.L:
                    read = DynamoValue.FromList(ReadValueList(ref reader));
                    break;
                case AttributeMember.NULL:
                    read = DynamoValue.FromNull(ReadBoolean(ref reader));
                    break;
                case AttributeMember.BOOL:
                    read = DynamoValue.FromBoolean(ReadBoolean(ref reader));
                    break;
                default:
                    reader.Skip();
                    read = null;
                    break;
            }

            if (read is not null)
            {
                value = read;
                types++;
            }
        }

        return types switch
        {
            0 => throw new InternalValidationException(EmptyValueMessage),
            1 => value!,
            _ => throw new InternalValidationException(AmbiguousValueMessage),
        };
    }

    /// <summary>Reads a single <see cref="DynamoValue"/> from a UTF-8 JSON payload.</summary>
    public static DynamoValue Read(ReadOnlySpan<byte> utf8Json)
    {
        var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { MaxDepth = 512 });
        if (!reader.Read())
        {
            throw new InternalSerializationException("Start of structure or map found where not expected");
        }

        return Read(ref reader);
    }

    private static AttributeMember MatchAttributeMember(ref Utf8JsonReader reader)
    {
        if (!reader.ValueIsEscaped && !reader.HasValueSequence)
        {
            var span = reader.ValueSpan;
            switch (span.Length)
            {
                case 1:
                    return span[0] switch
                    {
                        (byte)'S' => AttributeMember.S,
                        (byte)'N' => AttributeMember.N,
                        (byte)'B' => AttributeMember.B,
                        (byte)'M' => AttributeMember.M,
                        (byte)'L' => AttributeMember.L,
                        _ => AttributeMember.Unknown,
                    };
                case 2:
                    if (span[1] == (byte)'S')
                    {
                        return span[0] switch
                        {
                            (byte)'S' => AttributeMember.SS,
                            (byte)'N' => AttributeMember.NS,
                            (byte)'B' => AttributeMember.BS,
                            _ => AttributeMember.Unknown,
                        };
                    }

                    return AttributeMember.Unknown;
                case 4:
                    if (span.SequenceEqual("BOOL"u8))
                    {
                        return AttributeMember.BOOL;
                    }

                    if (span.SequenceEqual("NULL"u8))
                    {
                        return AttributeMember.NULL;
                    }

                    return AttributeMember.Unknown;
                default:
                    return AttributeMember.Unknown;
            }
        }

        if (reader.ValueTextEquals("S"u8)) return AttributeMember.S;
        if (reader.ValueTextEquals("N"u8)) return AttributeMember.N;
        if (reader.ValueTextEquals("B"u8)) return AttributeMember.B;
        if (reader.ValueTextEquals("M"u8)) return AttributeMember.M;
        if (reader.ValueTextEquals("L"u8)) return AttributeMember.L;
        if (reader.ValueTextEquals("SS"u8)) return AttributeMember.SS;
        if (reader.ValueTextEquals("NS"u8)) return AttributeMember.NS;
        if (reader.ValueTextEquals("BS"u8)) return AttributeMember.BS;
        if (reader.ValueTextEquals("BOOL"u8)) return AttributeMember.BOOL;
        if (reader.ValueTextEquals("NULL"u8)) return AttributeMember.NULL;
        return AttributeMember.Unknown;
    }

    /// <summary>Reads an item (or key): a map of attribute names to values.</summary>
    public static Dictionary<string, DynamoValue> ReadItem(ref Utf8JsonReader reader) => ReadMap(ref reader);

    private static Dictionary<string, DynamoValue> ReadMap(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new InternalSerializationException("Start of structure or map found where not expected");
        }

        var map = new Dictionary<string, DynamoValue>(StringComparer.Ordinal);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var key = reader.GetString()!;
            if (!reader.Read())
            {
                throw new InternalSerializationException("Start of structure or map found where not expected");
            }

            map[key] = Read(ref reader);
        }

        return map;
    }

    private static List<string> ReadStringList(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new InternalSerializationException("Unexpected value type in payload");
        }

        var list = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            list.Add(ReadString(ref reader));
        }

        return list;
    }

    private static List<byte[]> ReadBlobList(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new InternalSerializationException("Unexpected value type in payload");
        }

        var list = new List<byte[]>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            list.Add(ReadBlob(ref reader));
        }

        return list;
    }

    private static List<DynamoValue> ReadValueList(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new InternalSerializationException("Unexpected value type in payload");
        }

        var list = new List<DynamoValue>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            list.Add(Read(ref reader));
        }

        return list;
    }

    private static string ReadString(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.String
            ? reader.GetString()!
            : throw new InternalSerializationException("Unexpected value type in payload");

    private static bool ReadBoolean(ref Utf8JsonReader reader) => reader.TokenType switch
    {
        JsonTokenType.True => true,
        JsonTokenType.False => false,
        _ => throw new InternalSerializationException("Unexpected value type in payload"),
    };

    private static byte[] ReadBlob(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.String && reader.TryGetBytesFromBase64(out var bytes))
        {
            return bytes;
        }

        throw new InternalSerializationException("Base64 encoded value is invalid");
    }

    public static void Write(Utf8JsonWriter writer, DynamoValue value)
    {
        writer.WriteStartObject();
        switch (value.Type)
        {
            case DynamoType.S:
                writer.WriteString("S"u8, value.S);
                break;
            case DynamoType.N:
                writer.WriteString("N"u8, value.N);
                break;
            case DynamoType.B:
                writer.WriteBase64String("B"u8, value.B);
                break;
            case DynamoType.SS:
            {
                writer.WriteStartArray("SS"u8);
                var list = value.SS;
                for (var i = 0; i < list.Count; i++)
                {
                    writer.WriteStringValue(list[i]);
                }

                writer.WriteEndArray();
                break;
            }

            case DynamoType.NS:
            {
                writer.WriteStartArray("NS"u8);
                var list = value.NS;
                for (var i = 0; i < list.Count; i++)
                {
                    writer.WriteStringValue(list[i]);
                }

                writer.WriteEndArray();
                break;
            }

            case DynamoType.BS:
            {
                writer.WriteStartArray("BS"u8);
                var list = value.BS;
                for (var i = 0; i < list.Count; i++)
                {
                    writer.WriteBase64StringValue(list[i]);
                }

                writer.WriteEndArray();
                break;
            }

            case DynamoType.M:
                writer.WritePropertyName("M"u8);
                WriteItem(writer, value.M);
                break;
            case DynamoType.L:
            {
                writer.WriteStartArray("L"u8);
                var list = value.L;
                for (var i = 0; i < list.Count; i++)
                {
                    Write(writer, list[i]);
                }

                writer.WriteEndArray();
                break;
            }

            case DynamoType.NULL:
                writer.WriteBoolean("NULL"u8, value.NullStated);
                break;
            case DynamoType.BOOL:
                writer.WriteBoolean("BOOL"u8, value.Bool);
                break;
        }

        writer.WriteEndObject();
    }

    public static void WriteItem(Utf8JsonWriter writer, IReadOnlyDictionary<string, DynamoValue> item)
    {
        writer.WriteStartObject();
        if (item is Dictionary<string, DynamoValue> dict)
        {
            foreach (var entry in dict)
            {
                writer.WritePropertyName(entry.Key);
                Write(writer, entry.Value);
            }
        }
        else
        {
            foreach (var entry in item)
            {
                writer.WritePropertyName(entry.Key);
                Write(writer, entry.Value);
            }
        }

        writer.WriteEndObject();
    }

    /// <summary>The value as wire JSON, e.g. <c>{"S":"a"}</c>.</summary>
    public static string ToJson(DynamoValue value)
    {
        using var pooled = PooledArrayBufferWriter.Rent();
        using (var writer = PooledUtf8JsonWriter.Rent(pooled.Writer))
        {
            Write(writer.Writer, value);
            writer.Writer.Flush();
        }

#if NET
        return Encoding.UTF8.GetString(pooled.Writer.WrittenSpan);
#else
        return Encoding.UTF8.GetString(pooled.Writer.WrittenSpan.ToArray());
#endif
    }

    /// <summary>
    /// The value as DynamoDB's Java service renders an <c>AttributeValue</c> in a validation
    /// message: every member, the unset ones as <c>null</c>.
    /// </summary>
    public static string Render(DynamoValue value)
    {
        string Member(DynamoType type, Func<string> render) => value.Type == type ? render() : "null";

        return "AttributeValue("
            + "s=" + Member(DynamoType.S, () => value.S)
            + ", n=" + Member(DynamoType.N, () => value.N)
            + ", b=" + Member(DynamoType.B, () => JavaRendering.Blob(value.B))
            + ", iNT=null, dECIMAL=null, dOUBLE=null"
            + ", sS=" + Member(DynamoType.SS, () => JavaRendering.List(value.SS, s => s))
            + ", nS=" + Member(DynamoType.NS, () => JavaRendering.List(value.NS, s => s))
            + ", bS=" + Member(DynamoType.BS, () => JavaRendering.List(value.BS, JavaRendering.Blob))
            + ", iNTSET=null, dECIMALSET=null, dOUBLESET=null"
            + ", m=" + Member(DynamoType.M, () => JavaRendering.Map(value.M, Render))
            + ", l=" + Member(DynamoType.L, () => JavaRendering.List(value.L, Render))
            + ", nULL=" + Member(DynamoType.NULL, () => JavaRendering.Boolean(value.NullStated))
            + ", bOOL=" + Member(DynamoType.BOOL, () => JavaRendering.Boolean(value.Bool))
            + ")";
    }
}
