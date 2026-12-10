// Translated from behavioral/dynamodb/check_batch_write_item_update_request_entry_rejected.py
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

/// <summary>dynamodb.batch-write-item-update-request-entry-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriteItemUpdateRequestEntryRejected
{
    private const string Check = "batch-write-item-update-request-entry-rejected";

    /// <summary>
    /// BatchWriteItem has no update entry: an entry holding only an UpdateRequest is refused and the
    /// item is unchanged, and an UpdateRequest beside a PutRequest is ignored while the put applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-write-item-update-request-entry-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwi-upd-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var seed = Item(("pk", S("row")), ("v", N("1")));
        await ddb.PutItemAsync(table, seed);

        // The .NET SDK's WriteRequest has no UpdateRequest, so the bodies boto3's before-sign
        // handler rewrites go as raw requests.
        var updateOnly = Batch(table, new JsonObject { ["UpdateRequest"] = UpdateRequest() });
        var refused = await ctx.DynamoDbRaw("BatchWriteItem", updateOnly);
        Ensure(refused.StatusCode != HttpStatusCode.OK, $"expected the batch to be refused, but it succeeded: {refused.Body}");
        var got = (refused.ErrorCode, refused.ErrorMessage);
        var want = (
            "ValidationException",
            "Supplied AttributeValue has more than one datatypes set, " +
            "must contain exactly one of the supported datatypes");
        Ensure(got == want, $"a batch entry holding only an UpdateRequest gave {Py.Repr(got)}, expected {Py.Repr(want)}");
        var afterRefusal = await ddb.ConsistentItem(table, Item(("pk", S("row"))));
        Ensure(
            Py.Equal(afterRefusal, seed),
            $"the refused UpdateRequest entry changed the item to {Py.Repr(afterRefusal)}, expected {Py.Repr(seed)}");

        var put = Item(("pk", S("row")), ("v", N("3")));
        var updateBesidePut = Batch(table, new JsonObject
        {
            ["PutRequest"] = new JsonObject
            {
                ["Item"] = new JsonObject { ["pk"] = new JsonObject { ["S"] = "row" }, ["v"] = new JsonObject { ["N"] = "3" } },
            },
            ["UpdateRequest"] = UpdateRequest(),
        });
        var resp = await ctx.DynamoDbRaw("BatchWriteItem", updateBesidePut);
        Ensure(resp.StatusCode == HttpStatusCode.OK, $"the put beside an UpdateRequest was refused: {resp.Body}");
        var unprocessed = resp.Json!.Value.GetProperty("UnprocessedItems");
        Ensure(
            unprocessed.ValueKind == JsonValueKind.Object && !unprocessed.EnumerateObject().Any(),
            $"the put beside an UpdateRequest came back unprocessed: {Py.Repr(unprocessed)}");
        var afterPut = await ddb.ConsistentItem(table, Item(("pk", S("row"))));
        Ensure(
            Py.Equal(afterPut, put),
            $"after a PutRequest carrying an UpdateRequest beside it the item reads {Py.Repr(afterPut)}; " +
            $"expected exactly the put item {Py.Repr(put)}, with no attribute the update expression sets");

        // The same update expression is valid where updates are supported.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("row"))),
            UpdateExpression = "SET v = :n, w = :w",
            ExpressionAttributeValues = Item((":n", N("2")), (":w", S("from-update"))),
        });
        var updated = await ddb.ConsistentItem(table, Item(("pk", S("row"))));
        var wantUpdated = Item(("pk", S("row")), ("v", N("2")), ("w", S("from-update")));
        Ensure(
            Py.Equal(updated, wantUpdated),
            $"UpdateItem with the same expression left {Py.Repr(updated)}, expected {Py.Repr(wantUpdated)}");
    }

    /// <summary><c>{"Key": {"pk": {"S": "row"}}, **_UPDATE}</c>.</summary>
    private static JsonObject UpdateRequest() => new()
    {
        ["Key"] = new JsonObject { ["pk"] = new JsonObject { ["S"] = "row" } },
        ["UpdateExpression"] = "SET v = :n, w = :w",
        ["ExpressionAttributeValues"] = new JsonObject
        {
            [":n"] = new JsonObject { ["N"] = "2" },
            [":w"] = new JsonObject { ["S"] = "from-update" },
        },
    };

    private static string Batch(string table, JsonObject entry) =>
        new JsonObject { ["RequestItems"] = new JsonObject { [table] = new JsonArray(entry) } }.ToJsonString();
}
