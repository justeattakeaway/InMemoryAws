// Translated from behavioral/dynamodb/check_discovery_enabled_and_disabled_clients_share_items_and_refusals_on_own_table.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Amazon.Runtime;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.discovery-enabled-and-disabled-clients-share-items-and-refusals-on-own-table</summary>
[Category("AwsEvaluationSuite")]
public sealed class DiscoveryEnabledAndDisabledClientsShareItemsAndRefusalsOnOwnTable
{
    private const string Check = "discovery-enabled-and-disabled-clients-share-items-and-refusals-on-own-table";

    /// <summary>
    /// DescribeEndpoints names one address with a positive whole-minute cache period; a client with
    /// SDK endpoint discovery on describes endpoints and sends every table request to that address,
    /// one with it off never describes them, and both see the same items and refused update.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.discovery-enabled-and-disabled-clients-share-items-and-refusals-on-own-table")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var answer = await ctx.DynamoDbRaw("DescribeEndpoints", "{}");
        Ensure(answer.StatusCode == System.Net.HttpStatusCode.OK, $"DescribeEndpoints answered {(int)answer.StatusCode}: {Py.Repr(answer.Body[..Math.Min(300, answer.Body.Length)])}");
        var body = answer.Json!.Value;
        Ensure(
            body.EnumerateObject().Select(p => p.Name).SequenceEqual(["Endpoints"]) && body.GetProperty("Endpoints").GetArrayLength() == 1,
            $"DescribeEndpoints body {Py.Repr(body)}");
        var described = body.GetProperty("Endpoints")[0];
        Ensure(
            described.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).SequenceEqual(["Address", "CachePeriodInMinutes"]),
            $"endpoint {Py.Repr(described)}");
        var minutes = described.GetProperty("CachePeriodInMinutes");
        Ensure(
            minutes.ValueKind == JsonValueKind.Number && !minutes.GetRawText().Contains('.', StringComparison.Ordinal) && minutes.GetInt64() > 0,
            $"CachePeriodInMinutes {Py.Repr(minutes)}");
        var servedHost = new Uri($"https://{described.GetProperty("Address").GetString()}").Authority;

        // boto3's Config(endpoint_discovery_enabled=...) clients, each recording what it puts on the wire.
        // The .NET SDK's EndpointDiscoveryEnabled sends no DescribeEndpoints for DynamoDB, so the
        // discovering client does what botocore's discovery does: describe the endpoints through the
        // regional endpoint, then send its table requests to the address they name.
        var findingSends = new List<(string Operation, string Host)>();
        var fixedSends = new List<(string Operation, string Host)>();
        var regionalUrl = $"https://dynamodb.{ctx.Region}.amazonaws.com";
        using var discovery = SdkClient(ctx, regionalUrl, findingSends);
        var discovered = (await discovery.DescribeEndpointsAsync(new DescribeEndpointsRequest())).Endpoints;
        Ensure(discovered is { Count: > 0 }, $"the discovering client's DescribeEndpoints named no endpoint: {Py.Repr(discovered)}");
        using var finding = SdkClient(ctx, $"https://{discovered![0].Address}", findingSends);
        using var fixedClient = SdkClient(ctx, regionalUrl, fixedSends);

        var name = FidelityContext.UniqueName("sim2real-ddisc-");
        await fixedClient.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            KeySchema = [new KeySchemaElement("owner", KeyType.HASH), new KeySchemaElement("seq", KeyType.RANGE)],
            AttributeDefinitions = [new AttributeDefinition("owner", ScalarAttributeType.S), new AttributeDefinition("seq", ScalarAttributeType.N)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ctx.Dynamo, name, waitMaxAttempts: 75));
        await fixedClient.UntilActive(name, 240, state => $"table stayed {Py.Repr(state)} for 240 s");

        List<Dictionary<string, AttributeValue>> rows =
        [
            Item(("owner", S("acct-9")), ("seq", N("1")), ("rev", N("1")), ("note", S("alpha"))),
            Item(("owner", S("acct-9")), ("seq", N("2")), ("rev", N("1")), ("tags", L(S("x"), S("y")))),
            Item(("owner", S("acct-9")), ("seq", N("3")), ("rev", N("1")), ("blob", B(new byte[] { 0x07, 0x00 }))),
        ];
        await finding.PutItemAsync(name, rows[0]);
        await fixedClient.PutItemAsync(name, rows[1]);
        await finding.PutItemAsync(name, rows[2]);

        QueryRequest Query() => new()
        {
            TableName = name,
            KeyConditionExpression = "#o = :o",
            ExpressionAttributeNames = Names(("#o", "owner")),
            ExpressionAttributeValues = Item((":o", S("acct-9"))),
            ConsistentRead = true,
        };
        var seenFinding = (await finding.QueryAsync(Query())).Items;
        var seenFixed = (await fixedClient.QueryAsync(Query())).Items;
        Ensure(Py.Equal(seenFinding, rows), $"discovering client queried {Py.Repr(seenFinding)}, wrote {Py.Repr(rows)}");
        Ensure(Py.Equal(seenFixed, seenFinding), $"non-discovering client queried {Py.Repr(seenFixed)}, discovering one {Py.Repr(seenFinding)}");

        var key = Item(("owner", S("acct-9")), ("seq", N("2")));
        UpdateItemRequest Stale() => new()
        {
            TableName = name,
            Key = key,
            UpdateExpression = "SET note = :n, rev = :next",
            ConditionExpression = "rev = :want",
            ExpressionAttributeValues = Item((":n", S("late")), (":want", N("7")), (":next", N("8"))),
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
        };
        var viaFinding = await Refused(finding, Stale());
        var viaFixed = await Refused(fixedClient, Stale());
        Ensure(
            viaFinding.Code == "ConditionalCheckFailedException" && viaFinding.Message == "The conditional request failed" && Py.Equal(viaFinding.Item, rows[1]),
            $"discovering client's stale update got {Py.Repr(viaFinding)}");
        Ensure(
            viaFixed.Code == viaFinding.Code && viaFixed.Message == viaFinding.Message && Py.Equal(viaFixed.Item, viaFinding.Item),
            $"non-discovering client got {Py.Repr(viaFixed)}, discovering one {Py.Repr(viaFinding)}");
        foreach (var (label, client) in new[] { ("discovering", finding), ("non-discovering", fixedClient) })
        {
            var kept = await client.ConsistentItem(name, key);
            Ensure(Py.Equal(kept, rows[1]), $"{label} client reads {Py.Repr(kept)} after the refused updates");
        }

        await finding.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "SET note = :n, rev = :next",
            ConditionExpression = "rev = :want",
            ExpressionAttributeValues = Item((":n", S("late")), (":want", N("1")), (":next", N("2"))),
        });
        var updated = await fixedClient.ConsistentItem(name, key);
        Ensure(
            Py.Equal(updated, Item(("owner", S("acct-9")), ("seq", N("2")), ("rev", N("2")), ("tags", L(S("x"), S("y"))), ("note", S("late")))),
            $"the update with the current rev left {Py.Repr(updated)}");

        var describedOps = findingSends.Select(s => s.Operation).ToHashSet(StringComparer.Ordinal);
        Ensure(
            describedOps.Contains("DescribeEndpoints"),
            $"client with discovery on sent no DescribeEndpoints request; it sent {Py.Repr(Sorted(describedOps))}");
        var tableHosts = findingSends.Where(s => s.Operation != "DescribeEndpoints").Select(s => s.Host).ToList();
        Ensure(tableHosts.Count > 0, "client with discovery on sent no table requests");
        var elsewhere = Sorted(tableHosts.ToHashSet(StringComparer.Ordinal).Except([servedHost]));
        Ensure(elsewhere.Count == 0, $"discovering client sent table requests to {Py.Repr(elsewhere)}, not the described {Py.Repr(servedHost)}");
        var fixedDiscoveries = fixedSends.Count(s => s.Operation == "DescribeEndpoints");
        Ensure(fixedDiscoveries == 0, $"client with discovery off sent {fixedDiscoveries} DescribeEndpoints requests");
    }

    private static async Task<(string? Code, string? Message, Dictionary<string, AttributeValue>? Item)> Refused(IAmazonDynamoDB client, UpdateItemRequest request)
    {
        var error = await Refusal(() => client.UpdateItemAsync(request), output => $"the call was accepted, answering {output}");
        return (error.Code, error.Message, error.OldItem());
    }

    /// <summary>A client sending to <paramref name="serviceUrl"/>; every request it sends is noted in <paramref name="sends"/>.</summary>
    private static AmazonDynamoDBClient SdkClient(FidelityContext ctx, string serviceUrl, List<(string Operation, string Host)> sends)
    {
        var config = new AmazonDynamoDBConfig
        {
            ServiceURL = serviceUrl,
            AuthenticationRegion = ctx.Region,
            IgnoreConfiguredEndpointUrls = true,
            MaxErrorRetry = 0,
            HttpClientFactory = new RecordingHttpClientFactory(ctx.Cloud, sends),
        };
        return new AmazonDynamoDBClient(new BasicAWSCredentials("test", "test"), config);
    }

    private sealed class RecordingHttpClientFactory(InMemoryAwsCloud cloud, List<(string Operation, string Host)> sends) : HttpClientFactory
    {
#pragma warning disable CA2000 // The HttpClient owns and disposes the handlers.
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) =>
            new(new Recorder(sends) { InnerHandler = new InMemoryAwsHttpMessageHandler(cloud, AwsServiceType.DynamoDb) });
#pragma warning restore CA2000

        public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;

        public override bool DisposeHttpClientsAfterUse(IClientConfig clientConfig) => true;
    }

    /// <summary>The check's <c>before-send</c> hook: notes each request's operation and host.</summary>
    private sealed class Recorder(List<(string Operation, string Host)> sends) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var target = request.Headers.TryGetValues("X-Amz-Target", out var values) ? values.First() : string.Empty;
            lock (sends)
            {
                sends.Add((target[(target.LastIndexOf('.') + 1)..], request.RequestUri!.Authority));
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
