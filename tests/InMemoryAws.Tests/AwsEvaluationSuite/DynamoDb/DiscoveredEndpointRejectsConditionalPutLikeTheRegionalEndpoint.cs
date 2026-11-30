// Translated from behavioral/dynamodb/check_discovered_endpoint_rejects_conditional_put_like_the_regional_endpoint.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.discovered-endpoint-rejects-conditional-put-like-the-regional-endpoint</summary>
[Category("AwsEvaluationSuite")]
public sealed class DiscoveredEndpointRejectsConditionalPutLikeTheRegionalEndpoint
{
    private const string Check = "discovered-endpoint-rejects-conditional-put-like-the-regional-endpoint";

    /// <summary><c>(code, message, old item)</c> of a refused write; an unexpected success fails.</summary>
    private static async Task<(string? Code, string? Message, Dictionary<string, AttributeValue>? Item)> Refusal(Func<Task<PutItemResponse>> fn)
    {
        var error = await DynamoDbItemChecks.Refusal(fn, result => $"expected the conditional put to be refused, but it succeeded: {result}");
        return (error.Code, error.Message, error.OldItem());
    }

    private static Task<Dictionary<string, AttributeValue>?> Read(IAmazonDynamoDB ddb, string table, string pk) =>
        ddb.ConsistentItem(table, Item(("pk", S(pk))));

    private static async Task<List<string>> ScanKeys(IAmazonDynamoDB ddb, string table)
    {
        var keys = new List<string>();
        var request = new ScanRequest { TableName = table, ConsistentRead = true };
        while (true)
        {
            var page = await ddb.ScanAsync(request);
            keys.AddRange(page.Items.Select(i => i["pk"].S));
            if (page.LastEvaluatedKey is not { Count: > 0 })
            {
                return DynamoDbItemChecks.Sorted(keys);
            }

            request.ExclusiveStartKey = page.LastEvaluatedKey;
        }
    }

    /// <summary>
    /// A client sent to the address DescribeEndpoints names refuses a failed conditional put with the
    /// same code, message and old item as the regional client, and both see one unchanged table.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_DescribeEndpoints.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_PutItem.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.discovered-endpoint-rejects-conditional-put-like-the-regional-endpoint")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var regional = ctx.Dynamo;
        var endpoints = (await regional.DescribeEndpointsAsync(new DescribeEndpointsRequest())).Endpoints ?? [];
        Ensure(endpoints.Count == 1, $"expected one discovered endpoint, got {endpoints.Count}");
        var discovered = ctx.DynamoClient(serviceUrl: $"https://{endpoints[0].Address}");
        var table = FidelityContext.UniqueName("sim2real-discrej-");
        await regional.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(regional, table, waitMaxAttempts: 60));
        await discovered.UntilActive(table, 240, status => $"table never reached ACTIVE; last status {Py.Repr(status)}");

        var first = Item(("pk", S("order-1")), ("state", S("open")), ("qty", N("3")));
        await discovered.PutItemAsync(new PutItemRequest { TableName = table, Item = first });
        var seen = await Read(regional, table, "order-1");
        Ensure(Py.Equal(seen, first), $"regional client read {Py.Repr(seen)} after the discovered client wrote {Py.Repr(first)}");

        var clash = Item(("pk", S("order-1")), ("state", S("duplicate")), ("qty", N("9")));
        Func<Task<PutItemResponse>> ConditionalPut(IAmazonDynamoDB client, Dictionary<string, AttributeValue> item) =>
            () => client.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = item,
                ConditionExpression = "attribute_not_exists(pk)",
                ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            });

        var viaDiscovered = await Refusal(ConditionalPut(discovered, clash));
        Ensure((viaDiscovered.Code, viaDiscovered.Message) == DynamoDbItemChecks.ConditionFailed,
            $"discovered client refusal {Py.Repr((viaDiscovered.Code, viaDiscovered.Message))}, expected {Py.Repr(DynamoDbItemChecks.ConditionFailed)}");
        Ensure(Py.Equal(viaDiscovered.Item, first), $"refusal carried old item {Py.Repr(viaDiscovered.Item)}, not {Py.Repr(first)}");
        var viaRegional = await Refusal(ConditionalPut(regional, clash));
        Ensure((viaRegional.Code, viaRegional.Message) == (viaDiscovered.Code, viaDiscovered.Message) && Py.Equal(viaRegional.Item, viaDiscovered.Item),
            $"regional refusal {Py.Repr(viaRegional)} differs from the discovered one {Py.Repr(viaDiscovered)}");

        foreach (var (name, client) in new[] { ("discovered", (IAmazonDynamoDB)discovered), ("regional", regional) })
        {
            var kept = await Read(client, table, "order-1");
            Ensure(Py.Equal(kept, first), $"{name} client reads {Py.Repr(kept)} after the refused puts, not {Py.Repr(first)}");
        }

        var fresh = Item(("pk", S("order-2")), ("state", S("open")), ("qty", N("1")));
        await ConditionalPut(discovered, fresh)();
        var landed = await Read(regional, table, "order-2");
        Ensure(Py.Equal(landed, fresh), $"the legal conditional put on a new key left {Py.Repr(landed)}, not {Py.Repr(fresh)}");

        var regionalKeys = await ScanKeys(regional, table);
        var discoveredKeys = await ScanKeys(discovered, table);
        Ensure(regionalKeys.SequenceEqual(discoveredKeys) && discoveredKeys.SequenceEqual(["order-1", "order-2"]),
            $"scans disagree or hold the wrong keys: regional {Py.Repr(regionalKeys)}, "
            + $"discovered {Py.Repr(discoveredKeys)}");
    }
}
