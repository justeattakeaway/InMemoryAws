// Translated from behavioral/dynamodb/check_describe_endpoints_raw_answer_names_an_address_that_serves_own_table.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using System.Text;
using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.describe-endpoints-raw-answer-names-an-address-that-serves-own-table</summary>
[Category("AwsEvaluationSuite")]
public sealed class DescribeEndpointsRawAnswerNamesAnAddressThatServesOwnTable
{
    private const string Check = "describe-endpoints-raw-answer-names-an-address-that-serves-own-table";
    private const string Json10 = "application/x-amz-json-1.0";
    private static readonly byte[] Blob = [0x00, 0x01, .. "discovered"u8, 0xff];

    /// <summary>
    /// Sends one awsJson1_0 POST to <paramref name="baseUrl"/> and returns the raw response. The
    /// Python check signs it with SigV4; the cloud doesn't check DynamoDB signatures, so it is sent unsigned.
    /// </summary>
    private static async Task<(HttpStatusCode Status, byte[] Content, IReadOnlyDictionary<string, string> Headers)> Post(
        FidelityContext ctx, string baseUrl, string operation, string payload)
    {
        var http = ctx.RawHttpClient(AwsServiceType.DynamoDb);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUrl.TrimEnd('/') + "/"));
        request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(payload));
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(Json10);
        request.Headers.TryAddWithoutValidation("X-Amz-Target", $"DynamoDB_20120810.{operation}");
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "identity");
        using var response = await http.SendAsync(request, ctx.CancellationToken);
        var content = await response.Content.ReadAsByteArrayAsync(ctx.CancellationToken);
        var headers = response.Headers.Concat(response.Content.Headers)
            .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        return (response.StatusCode, content, headers);
    }

    /// <summary>Status, content type, request id and CRC32 of one answer; returns its decoded JSON.</summary>
    private static JsonElement GradedBody((HttpStatusCode Status, byte[] Content, IReadOnlyDictionary<string, string> Headers) resp, string what)
    {
        var text = Encoding.UTF8.GetString(resp.Content);
        Ensure(resp.Status == HttpStatusCode.OK, $"{what}: status {(int)resp.Status}, body {Py.Repr(text[..Math.Min(300, text.Length)])}");
        var sortedHeaders = Py.Repr(resp.Headers.Keys.Order(StringComparer.Ordinal).ToList());
        var ctype = resp.Headers.GetValueOrDefault("Content-Type");
        Ensure(ctype == Json10, $"{what}: Content-Type {Py.Repr(ctype)}, expected {Py.Repr(Json10)}");
        var rid = resp.Headers.GetValueOrDefault("x-amzn-RequestId") ?? string.Empty;
        Ensure(rid.Trim().Length > 0, $"{what}: no x-amzn-RequestId header in {sortedHeaders}");
        var crc = resp.Headers.GetValueOrDefault("x-amz-crc32");
        Ensure(crc is not null, $"{what}: no x-amz-crc32 header in {sortedHeaders}");
        var want = S3Fidelity.Crc32(resp.Content);
        Ensure(crc == want.ToString(System.Globalization.CultureInfo.InvariantCulture),
            $"{what}: x-amz-crc32 {Py.Repr(crc)} but the body's CRC32 is {want}");
        using var document = JsonDocument.Parse(resp.Content);
        return document.RootElement.Clone();
    }

    private static List<string> Keys(JsonElement json) => [.. json.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    /// <summary>
    /// A signed DescribeEndpoints POST answers 200 with a CRC32-checked body of one address and its
    /// cache period, and that address serves the caller's own table and the same discovery answer.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_DescribeEndpoints.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Programming.LowLevelAPI.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.describe-endpoints-raw-answer-names-an-address-that-serves-own-table")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var regional = $"https://dynamodb.{ctx.Region}.amazonaws.com";
        var raw = GradedBody(await Post(ctx, regional, "DescribeEndpoints", "{}"), "DescribeEndpoints");
        Ensure(Keys(raw).SequenceEqual(["Endpoints"]), $"DescribeEndpoints body keys {Py.Repr(Keys(raw))}");
        var endpoints = raw.GetProperty("Endpoints");
        Ensure(endpoints.ValueKind == JsonValueKind.Array && endpoints.GetArrayLength() == 1,
            $"expected exactly one regional endpoint, got {Py.Repr(endpoints)}");
        var entry = endpoints[0];
        Ensure(Keys(entry).SequenceEqual(["Address", "CachePeriodInMinutes"]), $"endpoint keys {Py.Repr(Keys(entry))}");
        var addressJson = entry.GetProperty("Address");
        var periodJson = entry.GetProperty("CachePeriodInMinutes");
        var address = addressJson.ValueKind == JsonValueKind.String ? addressJson.GetString()! : null;
        Ensure(address is not null && address == address.Trim() && address.Length > 0,
            $"Address must be a bare non-empty host, got {Py.Repr(addressJson)}");
        Ensure(!address.Contains('/', StringComparison.Ordinal), $"Address must carry no scheme or path, got {Py.Repr(address)}");
        Ensure(periodJson.ValueKind == JsonValueKind.Number && !periodJson.GetRawText().Contains('.', StringComparison.Ordinal)
            && periodJson.TryGetInt64(out var period) && period > 0,
            $"CachePeriodInMinutes must be a positive JSON integer, got {Py.Repr(periodJson)}");

        var discovered = $"https://{address}";
        var wrong = FidelityContext.PublishedUrlMismatch(discovered);
        if (wrong is null)
        {
            var labels = new Uri(discovered).Host.Split('.');
            var missing = new[] { "dynamodb", ctx.Region }.Where(l => !labels.Contains(l, StringComparer.Ordinal)).ToList();
            wrong = missing.Count == 0 ? null : $"the host of '{discovered}' has no {string.Join(", ", missing)} label";
        }

        Ensure(wrong is null, $"discovered address is not this Region's DynamoDB endpoint: {wrong}");
        var sdk = (await ddb.DescribeEndpointsAsync(new DescribeEndpointsRequest())).Endpoints ?? [];
        var sdkJson = sdk.Select(e => new Dictionary<string, object?> { ["Address"] = e.Address, ["CachePeriodInMinutes"] = e.CachePeriodInMinutes }).ToList();
        Ensure(Py.Equal(sdkJson, endpoints), $"SDK DescribeEndpoints {Py.Repr(sdkJson)} differs from the raw answer {Py.Repr(endpoints)}");

        var table = FidelityContext.UniqueName("sim2real-disc-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.UntilActive(table, 240, status => $"table never reached ACTIVE; last status {Py.Repr(status)}");
        var item = Item(
            ("pk", S("device#7")),
            ("reading", N("42")),
            ("blob", B(Blob)),
            ("flags", L(Bool(true), Null())),
            ("meta", M(("site", S("north")))));
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = item });

        var again = GradedBody(await Post(ctx, discovered, "DescribeEndpoints", "{}"), "DescribeEndpoints at the discovered address");
        Ensure(Py.Equal(again, raw), $"the discovered address answers discovery with {Py.Repr(again)}, not {Py.Repr(raw)}");
        var getItem = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["TableName"] = table,
            ["Key"] = new Dictionary<string, object> { ["pk"] = new Dictionary<string, string> { ["S"] = "device#7" } },
            ["ConsistentRead"] = true,
        });
        var got = GradedBody(await Post(ctx, discovered, "GetItem", getItem), "GetItem at the discovered address");
        using var wire = JsonDocument.Parse(
            "{\"Item\": {\"pk\": {\"S\": \"device#7\"}, \"reading\": {\"N\": \"42\"}, "
            + $"\"blob\": {{\"B\": \"{Convert.ToBase64String(Blob)}\"}}, "
            + "\"flags\": {\"L\": [{\"BOOL\": true}, {\"NULL\": true}]}, \"meta\": {\"M\": {\"site\": {\"S\": \"north\"}}}}}");
        Ensure(Py.Equal(got, wire.RootElement), $"GetItem at the discovered address returned {Py.Repr(got)}");
    }
}
