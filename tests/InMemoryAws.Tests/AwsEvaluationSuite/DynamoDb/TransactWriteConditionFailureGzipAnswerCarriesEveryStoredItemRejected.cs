// Translated from behavioral/dynamodb/check_transact_write_condition_failure_gzip_answer_carries_every_stored_item_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2.Model;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-condition-failure-gzip-answer-carries-every-stored-item-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteConditionFailureGzipAnswerCarriesEveryStoredItemRejected
{
    private const string Check = "transact-write-condition-failure-gzip-answer-carries-every-stored-item-rejected";
    private const string JsonType = "application/x-amz-json-1.0";
    private const int Slots = 4;

    /// <summary>
    /// A TransactionCanceledException answer with gzip accepted arrives gzip-encoded, CRC32 over the
    /// compressed bytes, holding each stored item; nothing is written, and attribute_exists writes all.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_TransactWriteItems.html
    /// Reference: https://docs.aws.amazon.com/sdk-for-ruby/v3/api/Aws/DynamoDB/Plugins/CRC32Validation/Handler.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-condition-failure-gzip-answer-carries-every-stored-item-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-gztx-");
        await ddb.CreateKeyedTable(table, "bin", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var stored = new List<Dictionary<string, AttributeValue>>();
        for (var slot = 0; slot < Slots; slot++)
        {
            var note = $"bin {slot} inventory: " + string.Concat(Enumerable.Repeat("four crates of washers, two of bolts. ", 30));
            var item = Item(("bin", S($"bin-{slot}")), ("note", S(note)));
            await ddb.PutItemAsync(table, item);
            stored.Add(item);
        }

        var endpoints = (await ddb.DescribeEndpointsAsync(new DescribeEndpointsRequest())).Endpoints;
        Ensure(endpoints.Count == 1, $"DescribeEndpoints answered {endpoints.Count} endpoints, expected one");
        var endpoint = $"https://{endpoints[0].Address}";
        var refused = Transaction(table, "attribute_not_exists(bin)", "overwritten");

        var (status, headers, wire) = await Post(ctx, endpoint, "TransactWriteItems", refused, "gzip");
        Ensure(status == 400, $"the conflicting transaction answered {status}");
        var encoding = headers.GetValueOrDefault("Content-Encoding");
        Ensure(encoding == "gzip", $"refusal answered Content-Encoding {Py.Repr(encoding)}, {wire.Length} bytes");
        var crc = headers.GetValueOrDefault("x-amz-crc32");
        Ensure(
            crc == S3Fidelity.Crc32(wire).ToString(CultureInfo.InvariantCulture),
            $"x-amz-crc32 {Py.Repr(crc)} is not the CRC32 of the {wire.Length} compressed bytes");
        var error = Loads(Gunzip(wire));
        var reasons = string.Join(", ", Enumerable.Repeat("ConditionalCheckFailed", Slots));
        var wantMessage = $"Transaction cancelled, please refer cancellation reasons for specific reasons [{reasons}]";
        var got = (Text(error, "__type"), Text(error, "Message"));
        Ensure(
            got == ("com.amazonaws.dynamodb.v20120810#TransactionCanceledException", wantMessage),
            $"refusal type and message {Py.Repr(got)}");
        var wantReasons = stored.Select(item => new Dictionary<string, object?>
        {
            ["Code"] = "ConditionalCheckFailed",
            ["Item"] = item,
            ["Message"] = "The conditional request failed",
        }).ToList();
        JsonElement? gotReasons = error.TryGetProperty("CancellationReasons", out var r) ? r : null;
        Ensure(Py.Equal(gotReasons, wantReasons), $"CancellationReasons {Py.Repr(gotReasons)}");

        (status, headers, var plain) = await Post(ctx, endpoint, "TransactWriteItems", refused, "identity");
        Ensure(status == 400, $"identity copy of the conflicting transaction answered {status}");
        Ensure(
            !headers.ContainsKey("Content-Encoding"),
            $"identity refusal answered Content-Encoding {Py.Repr(headers.GetValueOrDefault("Content-Encoding"))}");
        Ensure(Py.Equal(Loads(plain), error), "identity refusal differs from the decoded gzip refusal");

        foreach (var item in stored)
        {
            var kept = await ddb.ConsistentItem(table, Item(("bin", item["bin"])));
            Ensure(
                Py.Equal(kept, item),
                $"{item["bin"].S} reads note {Py.Repr(kept?.GetValueOrDefault("note"))} after the refusal");
        }

        var accepted = Transaction(table, "attribute_exists(bin)", "restocked");
        (status, headers, wire) = await Post(ctx, endpoint, "TransactWriteItems", accepted, "gzip");
        Ensure(status == 200, $"attribute_exists transaction answered {status}: {Py.Repr(wire[..Math.Min(200, wire.Length)])}");
        var body = headers.GetValueOrDefault("Content-Encoding") == "gzip" ? Gunzip(wire) : wire;
        Ensure(
            Py.Equal(Loads(body), new Dictionary<string, object?>()),
            $"attribute_exists transaction answered {Py.Repr(body[..Math.Min(200, body.Length)])}");
        for (var slot = 0; slot < Slots; slot++)
        {
            var now = await ddb.ConsistentItem(table, Item(("bin", S($"bin-{slot}"))));
            Ensure(
                Py.Equal(now, Item(("bin", S($"bin-{slot}")), ("note", S("restocked")))),
                $"bin-{slot} reads {Py.Repr(now)} after the accepted transaction");
        }
    }

    /// <summary>
    /// POST one request; the body comes back exactly as it crossed the wire. The Python check signs it
    /// with SigV4; the cloud doesn't check DynamoDB signatures, so it is sent unsigned.
    /// </summary>
    private static async Task<(int Status, IReadOnlyDictionary<string, string> Headers, byte[] Raw)> Post(
        FidelityContext ctx, string endpoint, string operation, JsonObject document, string accept)
    {
        var http = ctx.RawHttpClient(AwsServiceType.DynamoDb);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint.TrimEnd('/') + "/"));
        request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(document));
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(JsonType);
        request.Headers.TryAddWithoutValidation("X-Amz-Target", $"DynamoDB_20120810.{operation}");
        request.Headers.TryAddWithoutValidation("Accept-Encoding", accept);
        using var response = await http.SendAsync(request, ctx.CancellationToken);
        var raw = await response.Content.ReadAsByteArrayAsync(ctx.CancellationToken);
        var headers = response.Headers.Concat(response.Content.Headers)
            .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        return ((int)response.StatusCode, headers, raw);
    }

    private static JsonObject Transaction(string table, string condition, string rewrite) => new()
    {
        ["TransactItems"] = new JsonArray([.. Enumerable.Range(0, Slots).Select(slot => new JsonObject
        {
            ["Put"] = new JsonObject
            {
                ["TableName"] = table,
                ["Item"] = new JsonObject
                {
                    ["bin"] = new JsonObject { ["S"] = $"bin-{slot}" },
                    ["note"] = new JsonObject { ["S"] = rewrite },
                },
                ["ConditionExpression"] = condition,
                ["ReturnValuesOnConditionCheckFailure"] = "ALL_OLD",
            },
        })]),
    };

    private static byte[] Gunzip(byte[] compressed)
    {
        using var gzip = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress);
        using var plain = new MemoryStream();
        gzip.CopyTo(plain);
        return plain.ToArray();
    }

    private static JsonElement Loads(byte[] json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string? Text(JsonElement json, string member) =>
        json.TryGetProperty(member, out var value) ? value.GetString() : null;
}
