using System.Buffers;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using InMemoryAws.DynamoDb;
using InMemoryAws.Http.Handlers;
#if NETSTANDARD2_0
using InMemoryAws.Http.Internal;
#endif

namespace InMemoryAws.Http;

/// <summary>
/// DynamoDB and DynamoDB Streams over the JSON 1.0 protocol: a POST with an <c>X-Amz-Target</c> of
/// <c>DynamoDB_20120810.Operation</c> (or <c>DynamoDBStreams_20120810.Operation</c>) and a JSON body.
/// Transport-neutral, so the library's HTTP handler and the server answer alike. Every response,
/// error or not, carries the <c>x-amz-crc32</c> header SDKs check.
/// </summary>
internal static class DynamoDbWireProtocol
{
    public const string ContentType = "application/x-amz-json-1.0";
    public const string DynamoDbTargetPrefix = "DynamoDB_20120810";
    public const string StreamsTargetPrefix = "DynamoDBStreams_20120810";

    /// <summary>
    /// Deep enough for an item nested past DynamoDB's 32 levels (each level is two JSON levels), so
    /// DynamoDB's own nesting refusal is what such an item gets.
    /// </summary>
    private static readonly JsonReaderOptions ReaderOptions = new() { MaxDepth = 512 };

    /// <summary>Whether <paramref name="target"/> is a DynamoDB or DynamoDB Streams <c>X-Amz-Target</c>.</summary>
    public static bool IsTarget(string? target) =>
        target is not null
        && (target.StartsWith(DynamoDbTargetPrefix + ".", StringComparison.Ordinal)
            || target.StartsWith(StreamsTargetPrefix + ".", StringComparison.Ordinal));

    /// <summary>
    /// The refusal of a request that signs two ways at once, with an <c>Authorization</c> header and
    /// presigned-URL (<c>X-Amz-Algorithm</c>) query parameters: DynamoDB answers it before reading the
    /// request, with no message; null for any other request.
    /// </summary>
    public static WireResponse? ConflictingSignatures(bool hasAuthorizationHeader, bool hasAlgorithmQuery, ArrayBufferWriter<byte> output) =>
        hasAuthorizationHeader && hasAlgorithmQuery
            ? Error(output, "InvalidSignatureException", string.Empty, HttpStatusCode.BadRequest, null)
            : null;

    /// <summary>
    /// Serves one request for <paramref name="region"/> of <paramref name="cloud"/>, writing the JSON
    /// response, or the error document, to <paramref name="output"/>. Only cancellation escapes.
    /// </summary>
    /// <remarks>
    /// DynamoDB and DynamoDB Streams share this one protocol, and the target names which of the two
    /// a request is for, so this builds the client itself.
    /// </remarks>
    public static WireResponse Handle(
        string? target,
        ReadOnlyMemory<byte> body,
        InMemoryAwsCloud cloud,
        string? region,
        ArrayBufferWriter<byte> output,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var (isStreams, operation, isOperation) = ParseTarget(target);

#if NET
        using var activity = isOperation ? WireTracing.Start(isStreams ? "DynamoDBStreams" : "DynamoDB", operation) : null;
#endif
        WireResponse response;
        Exception? failure = null;
        try
        {
            if (!isOperation)
            {
                throw new InternalUnknownOperationException();
            }

            var reader = new Utf8JsonReader(body.Length == 0 ? "{}"u8 : body.Span, ReaderOptions);
            try
            {
                if (!reader.Read())
                {
                    throw new InternalSerializationException("Start of structure or map found where not expected.");
                }
            }
            catch (JsonException)
            {
                throw new InternalSerializationException("Start of structure or map found where not expected.");
            }

            using (var pooledWriter = PooledUtf8JsonWriter.RentRelaxed(output))
            {
                try
                {
                    if (isStreams)
                    {
                        DynamoDbStreamsOperationDispatcher.Dispatch(
                            operation, ref reader, new InternalDynamoDbStreamsClient(cloud, region), pooledWriter.Writer, cancellationToken);
                    }
                    else
                    {
                        DynamoDbOperationDispatcher.Dispatch(
                            operation, ref reader, new InternalDynamoDbClient(cloud, region), pooledWriter.Writer, cancellationToken);
                    }

                    if (reader.Read())
                    {
                        throw new InternalSerializationException("Start of structure or map found where not expected.");
                    }
                }
                catch (JsonException)
                {
                    throw new InternalSerializationException("Start of structure or map found where not expected.");
                }

                pooledWriter.Writer.Flush();
            }

            response = Answer(output, HttpStatusCode.OK);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (AwsServiceException ex) when (IsMissingTableName(target, ex))
        {
            // DynamoDB finds an absent TableName itself, before the model's constraints are walked,
            // and says so in its own sentence (DeleteTable alone answers with the model's clause).
            failure = ex;
            response = Error(output, "ValidationException", "The parameter 'TableName' is required but was not present in the request", HttpStatusCode.BadRequest, null);
        }
        catch (AwsServiceException ex) when (BareReturnConsumedCapacityClause(target, ex) is { } clause)
        {
            // UpdateItem checks ReturnConsumedCapacity itself and states the clause alone.
            failure = ex;
            response = Error(output, "ValidationException", clause, HttpStatusCode.BadRequest, null);
        }
        catch (AwsServiceException ex)
        {
            failure = ex;
            response = Error(output, ex.ErrorCode ?? "InternalServerError", ex.Message, ex.StatusCode, ex as IAwsJsonErrorMembers);
        }
        catch (NotSupportedException ex)
        {
            // An operation the cloud doesn't emulate (S3 exports, Kinesis destinations, ...).
            failure = ex;
            response = Error(output, "UnknownOperationException", ex.Message, HttpStatusCode.BadRequest, null);
        }
#pragma warning disable CA1031 // Any other failure is an internal error, answered in the protocol.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            failure = ex;
            response = Error(output, "InternalServerError", ex.Message, HttpStatusCode.InternalServerError, null);
        }

#if NET
        WireTracing.Complete(activity, response.Status, failure);
#endif
        return response;
    }

    private static (bool IsStreams, string Operation, bool IsOperation) ParseTarget(string? target)
    {
        if (target is null)
        {
            return (false, string.Empty, false);
        }

        var dot = target.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0)
        {
            return (false, string.Empty, false);
        }

        var service = target.AsSpan(0, dot);
        var opSpan = target.AsSpan(dot + 1);
        if (service.SequenceEqual(DynamoDbTargetPrefix.AsSpan()))
        {
            var operation = InternCommonDynamoDbOperation(opSpan);
            return (false, operation, DynamoDbOperationDispatcher.IsOperation(operation));
        }

        if (service.SequenceEqual(StreamsTargetPrefix.AsSpan()))
        {
            var operation = opSpan.ToString();
            return (true, operation, DynamoDbStreamsOperationDispatcher.IsOperation(operation));
        }

        return (false, string.Empty, false);
    }

    private static string InternCommonDynamoDbOperation(ReadOnlySpan<char> op) => op switch
    {
        "GetItem" => "GetItem",
        "PutItem" => "PutItem",
        "UpdateItem" => "UpdateItem",
        "DeleteItem" => "DeleteItem",
        "Query" => "Query",
        "Scan" => "Scan",
        "BatchGetItem" => "BatchGetItem",
        "BatchWriteItem" => "BatchWriteItem",
        "TransactGetItems" => "TransactGetItems",
        "TransactWriteItems" => "TransactWriteItems",
        "CreateTable" => "CreateTable",
        "DescribeTable" => "DescribeTable",
        "UpdateTable" => "UpdateTable",
        "DeleteTable" => "DeleteTable",
        "ListTables" => "ListTables",
        "ExecuteStatement" => "ExecuteStatement",
        "BatchExecuteStatement" => "BatchExecuteStatement",
        "ExecuteTransaction" => "ExecuteTransaction",
        _ => op.ToString(),
    };

    private static string? BareReturnConsumedCapacityClause(string? target, AwsServiceException ex)
    {
        const string Envelope = "1 validation error detected: ";
        return ex is InternalValidationException
            && string.Equals(target, DynamoDbTargetPrefix + ".UpdateItem", StringComparison.Ordinal)
            && ex.Message.StartsWith(Envelope + "Value '", StringComparison.Ordinal)
            && ex.Message.Contains("' at 'returnConsumedCapacity' failed to satisfy constraint: ", StringComparison.Ordinal)
            ? ex.Message[Envelope.Length..]
            : null;
    }

    private static bool IsMissingTableName(string? target, AwsServiceException ex) =>
        ex is InternalValidationException
        && target is not null
        && target.StartsWith(DynamoDbTargetPrefix + ".", StringComparison.Ordinal)
        && !string.Equals(target, DynamoDbTargetPrefix + ".DeleteTable", StringComparison.Ordinal)
        && ex.Message.Contains(AwsValidation.Missing("tableName"), StringComparison.Ordinal);

    /// <summary>Writes an error document over whatever <paramref name="output"/> holds so far.</summary>
    private static WireResponse Error(ArrayBufferWriter<byte> output, string code, string message, HttpStatusCode status, IAwsJsonErrorMembers? members)
    {
        output.ResetWrittenCount();
        using (var pooledWriter = PooledUtf8JsonWriter.RentRelaxed(output))
        {
            var writer = pooledWriter.Writer;
            writer.WriteStartObject();
            writer.WriteString("__type"u8, $"{ErrorNamespace(code)}#{code}");
            if (message.Length > 0)
            {
                // The service framework's SerializationException spells the member Message.
                if (code == "SerializationException")
                {
                    writer.WriteString("Message"u8, message);
                }
                else
                {
                    writer.WriteString("message"u8, message);
                }
            }

            members?.WriteMembers(writer);
            writer.WriteEndObject();
            writer.Flush();
        }

        return Answer(output, status);
    }

    /// <summary>The answer for the body <paramref name="output"/> holds, with that body's CRC32.</summary>
    private static WireResponse Answer(ArrayBufferWriter<byte> output, HttpStatusCode status) =>
        new(status, ContentType, WireResponse.NewDynamoDbRequestId(), crc32: Http.Crc32.Compute(output.WrittenSpan).ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// The namespace DynamoDB's <c>__type</c> names an error in: its request validation and
    /// protocol errors come from the service framework, the rest from DynamoDB itself.
    /// </summary>
    private static string ErrorNamespace(string code) => code switch
    {
        "ValidationException" => "com.amazon.coral.validate",
        "SerializationException" or "UnknownOperationException" or "AccessDeniedException"
            or "MissingAuthenticationTokenException" or "UnrecognizedClientException"
            or "IncompleteSignatureException" or "InvalidSignatureException" => "com.amazon.coral.service",
        _ => "com.amazonaws.dynamodb.v20120810",
    };
}

/// <summary>The CRC-32 (IEEE 802.3) checksum, which DynamoDB sends as <c>x-amz-crc32</c>.</summary>
internal static class Crc32
{
    private static readonly uint[] Table0 = BuildTable0();
    private static readonly uint[] Table1 = BuildNextTable(Table0);
    private static readonly uint[] Table2 = BuildNextTable(Table1);
    private static readonly uint[] Table3 = BuildNextTable(Table2);

    private static uint[] BuildTable0()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            }

            table[i] = value;
        }

        return table;
    }

    private static uint[] BuildNextTable(uint[] previous)
    {
        var t0 = Table0;
        var table = new uint[256];
        for (var i = 0; i < 256; i++)
        {
            var c = previous[i];
            table[i] = t0[c & 0xFF] ^ (c >> 8);
        }

        return table;
    }

    public static uint Compute(ReadOnlySpan<byte> data)
    {
        var t0 = Table0;
        var t1 = Table1;
        var t2 = Table2;
        var t3 = Table3;
        var crc = 0xFFFFFFFFu;
        var i = 0;
        var length = data.Length;

        while (i + 4 <= length)
        {
            crc ^= (uint)(data[i] | (data[i + 1] << 8) | (data[i + 2] << 16) | (data[i + 3] << 24));
            crc = t3[crc & 0xFF] ^ t2[(crc >> 8) & 0xFF] ^ t1[(crc >> 16) & 0xFF] ^ t0[crc >> 24];
            i += 4;
        }

        while (i < length)
        {
            crc = t0[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            i++;
        }

        return ~crc;
    }
}
