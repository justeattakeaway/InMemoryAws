// Translated from behavioral/dynamodb/check_gzip_accepted_query_answer_crc32_covers_the_compressed_bytes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.gzip-accepted-query-answer-crc32-covers-the-compressed-bytes</summary>
[Category("AwsEvaluationSuite")]
public sealed class GzipAcceptedQueryAnswerCrc32CoversTheCompressedBytes
{
    private const string Check = "gzip-accepted-query-answer-crc32-covers-the-compressed-bytes";
    private const string Media = "application/x-amz-json-1.0";
    private const int Readings = 12;

    /// <summary>
    /// A Query answer sent to the discovered address with gzip accepted arrives gzip-encoded, its
    /// x-amz-crc32 covers the compressed bytes, and it decodes to the identity answer and the items.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Programming.LowLevelAPI.html
    /// Reference: https://docs.aws.amazon.com/sdk-for-ruby/v3/api/Aws/DynamoDB/Plugins/CRC32Validation/Handler.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.gzip-accepted-query-answer-crc32-covers-the-compressed-bytes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-gzq-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            KeySchema = [new KeySchemaElement("sensor", KeyType.HASH), new KeySchemaElement("minute", KeyType.RANGE)],
            AttributeDefinitions = [new AttributeDefinition("sensor", ScalarAttributeType.S), new AttributeDefinition("minute", ScalarAttributeType.N)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);

        var written = new List<Dictionary<string, AttributeValue>>();
        for (var minute = 0; minute < Readings; minute++)
        {
            var item = Item(
                ("sensor", S("boiler-3")),
                ("minute", N(minute.ToString(CultureInfo.InvariantCulture))),
                ("log", S($"minute {minute:00}: " + string.Concat(Enumerable.Repeat("pressure nominal; valve closed. ", 40)))));
            await ddb.PutItemAsync(name, item);
            written.Add(item);
        }

        var endpoints = (await ddb.DescribeEndpointsAsync(new DescribeEndpointsRequest())).Endpoints;
        Ensure(endpoints.Count == 1, $"DescribeEndpoints named {endpoints.Count} endpoints, expected one");
        var baseUrl = $"https://{endpoints[0].Address}";
        var query = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["TableName"] = name,
            ["KeyConditionExpression"] = "sensor = :s",
            ["ExpressionAttributeValues"] = new Dictionary<string, object> { [":s"] = new Dictionary<string, string> { ["S"] = "boiler-3" } },
            ["ConsistentRead"] = true,
        });

        var (status, headers, packed) = await RawCall(ctx, baseUrl, "Query", query, "gzip");
        Ensure(status == 200, $"gzip-accepting Query answered {status}: {Start(packed)}");
        var encoding = headers.GetValueOrDefault("Content-Encoding");
        Ensure(
            encoding == "gzip",
            $"gzip-accepting Query answered Content-Encoding {Py.Repr(encoding)}, {packed.Length} bytes");
        Ensure(headers.GetValueOrDefault("Content-Type") == Media, $"Content-Type {Py.Repr(headers.GetValueOrDefault("Content-Type"))}");
        CrcMatches(headers, packed, "gzip answer");
        var unpacked = Unzip(packed);
        Ensure(
            packed.Length < unpacked.Length,
            $"compressed answer is {packed.Length} bytes, its decoded body {unpacked.Length}");
        using var decodedDocument = JsonDocument.Parse(unpacked);
        var decoded = decodedDocument.RootElement;
        Ensure(
            Py.Equal(decoded, new Dictionary<string, object?> { ["Items"] = written, ["Count"] = Readings, ["ScannedCount"] = Readings }),
            $"decoded gzip answer holds keys {Py.Repr(Sorted(decoded.EnumerateObject().Select(p => p.Name)))}, " +
            $"Count {(decoded.TryGetProperty("Count", out var count) ? Py.Repr(count) : "None")}, " +
            $"minutes {Py.Repr(Minutes(decoded))}");

        (status, headers, var plain) = await RawCall(ctx, baseUrl, "Query", query, "identity");
        Ensure(status == 200, $"identity Query answered {status}: {Start(plain)}");
        encoding = headers.GetValueOrDefault("Content-Encoding");
        Ensure(encoding is null, $"identity Query answered Content-Encoding {Py.Repr(encoding)}");
        CrcMatches(headers, plain, "identity answer");
        using var plainDocument = JsonDocument.Parse(plain);
        Ensure(
            Py.Equal(plainDocument.RootElement, decoded),
            $"identity answer ({plain.Length} bytes) differs from the decoded gzip answer");
    }

    /// <summary>
    /// One JSON 1.0 POST; returns status, headers and the undecoded wire bytes. The Python check signs
    /// it with SigV4; the cloud doesn't check DynamoDB signatures, so it is sent unsigned.
    /// </summary>
    private static async Task<(int Status, Dictionary<string, string> Headers, byte[] Wire)> RawCall(
        FidelityContext ctx, string baseUrl, string operation, string payload, string acceptEncoding)
    {
        var http = ctx.RawHttpClient(AwsServiceType.DynamoDb);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUrl.TrimEnd('/') + "/"));
        request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(payload));
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(Media);
        request.Headers.TryAddWithoutValidation("X-Amz-Target", $"DynamoDB_20120810.{operation}");
        request.Headers.TryAddWithoutValidation("Accept-Encoding", acceptEncoding);
        using var response = await http.SendAsync(request, ctx.CancellationToken);
        var wire = await response.Content.ReadAsByteArrayAsync(ctx.CancellationToken);
        var headers = response.Headers.Concat(response.Content.Headers)
            .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        return ((int)response.StatusCode, headers, wire);
    }

    private static void CrcMatches(Dictionary<string, string> headers, byte[] wire, string label)
    {
        var header = headers.GetValueOrDefault("x-amz-crc32");
        var computed = S3Fidelity.Crc32(wire);
        Ensure(
            header == computed.ToString(CultureInfo.InvariantCulture),
            $"{label}: x-amz-crc32 {Py.Repr(header)}, CRC32 of the {wire.Length} bytes on the wire is {computed}");
    }

    private static byte[] Unzip(byte[] packed)
    {
        using var gzip = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }

    private static string Start(byte[] wire) => Py.Repr(wire.Take(200).ToArray());

    private static List<JsonElement> Minutes(JsonElement answer) =>
        answer.TryGetProperty("Items", out var items) ? [.. items.EnumerateArray().Select(i => i.GetProperty("minute"))] : [];
}
