// Translated from behavioral/dynamodb/check_batch_write_put_request_condition_is_not_honoured_and_item_is_replaced.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-write-put-request-condition-is-not-honoured-and-item-is-replaced</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWritePutRequestConditionIsNotHonouredAndItemIsReplaced
{
    private const string Check = "batch-write-put-request-condition-is-not-honoured-and-item-is-replaced";
    private const string Guard = "attribute_not_exists(pk)";

    /// <summary>
    /// BatchWriteItem takes no condition: a PutRequest carrying one replaces the existing item whole,
    /// while PutItem with the same condition on the same item is refused and leaves it untouched.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-write-put-request-condition-is-not-honoured-and-item-is-replaced")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwcond-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var seeded = Item(("pk", S("order-7")), ("state", S("placed")), ("note", S("keep me")));
        await ddb.PutItemAsync(table, seeded);

        var got = (await Refusal(
            () => ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = Item(("pk", S("order-7")), ("state", S("shipped"))),
                ConditionExpression = Guard,
            }),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(got == ConditionFailed, $"PutItem guarded by {Guard} on an existing item gave {Py.Repr(got)}");
        Ensure(
            Py.Equal(await Read(ddb, table, "order-7"), seeded),
            $"the refused PutItem changed the item to {Py.Repr(await Read(ddb, table, "order-7"))}");

        // The .NET SDK's PutRequest has no ConditionExpression, so the body boto3's before-sign
        // handler rewrites goes as a raw request: every PutRequest carries the guard.
        var entries = new JsonArray(
            Put(("order-7", "shipped")),
            Put(("order-8", "placed")));
        var body = new JsonObject { ["RequestItems"] = new JsonObject { [table] = entries } };
        var output = await ctx.DynamoDbRaw("BatchWriteItem", body.ToJsonString());
        Ensure(output.StatusCode == HttpStatusCode.OK, $"the batch carrying conditions was refused: {output.Body}");
        var unprocessed = output.Json!.Value.TryGetProperty("UnprocessedItems", out var u) ? u : (JsonElement?)null;
        Ensure(
            unprocessed is { ValueKind: JsonValueKind.Object } some && !some.EnumerateObject().Any(),
            $"the batch left items unprocessed: {Py.Repr(unprocessed)}");
        var replaced = await Read(ddb, table, "order-7");
        Ensure(
            Py.Equal(replaced, Item(("pk", S("order-7")), ("state", S("shipped")))),
            $"the batch put over an existing item should replace it whole, ignoring the condition; read {Py.Repr(replaced)}");
        var fresh = await Read(ddb, table, "order-8");
        Ensure(Py.Equal(fresh, Item(("pk", S("order-8")), ("state", S("placed")))), $"the new batch item reads {Py.Repr(fresh)}");
        var scanned = await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true, Select = Select.COUNT });
        Ensure(scanned.Count == 2, $"the table should hold exactly the two keys written, counted {Py.Repr(scanned.Count)}");
    }

    private static JsonObject Put((string Pk, string State) item) => new()
    {
        ["PutRequest"] = new JsonObject
        {
            ["Item"] = new JsonObject
            {
                ["pk"] = new JsonObject { ["S"] = item.Pk },
                ["state"] = new JsonObject { ["S"] = item.State },
            },
            ["ConditionExpression"] = Guard,
        },
    };

    private static Task<Dictionary<string, AttributeValue>?> Read(IAmazonDynamoDB ddb, string table, string key) =>
        ddb.ConsistentItem(table, Item(("pk", S(key))));
}
