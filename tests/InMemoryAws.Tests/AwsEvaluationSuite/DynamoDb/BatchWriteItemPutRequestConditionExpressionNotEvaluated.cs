// Translated from behavioral/dynamodb/check_batch_write_item_put_request_condition_expression_not_evaluated.py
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

/// <summary>dynamodb.batch-write-item-put-request-condition-expression-not-evaluated</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriteItemPutRequestConditionExpressionNotEvaluated
{
    private const string Check = "batch-write-item-put-request-condition-expression-not-evaluated";
    private const string Guard = "attribute_not_exists(pk)";

    /// <summary>
    /// BatchWriteItem puts take no condition: a ConditionExpression inside a PutRequest is not
    /// evaluated, so the put overwrites an item that the same guard on PutItem protects.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-write-item-put-request-condition-expression-not-evaluated")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwi-cond-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var original = Item(("pk", S("guarded")), ("owner", S("first")));
        await ddb.PutItemAsync(table, original);

        // PutItem honours the guard: the item exists, so the put is refused and nothing changes.
        var challenger = Item(("pk", S("guarded")), ("owner", S("second")));
        var got = (await Refusal(
            () => ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = challenger, ConditionExpression = Guard }),
            result => $"expected the guarded put to be refused, but it returned {result}")).CodeAndMessage();
        var want = ConditionFailed;
        Ensure(got == want, $"PutItem with {Guard} on an existing item gave {Py.Repr(got)}, expected {Py.Repr(want)}");
        var kept = await Read(ddb, table);
        Ensure(Py.Equal(kept, original), $"the refused PutItem changed the item to {Py.Repr(kept)}, expected {Py.Repr(original)}");

        // The .NET SDK's PutRequest has no ConditionExpression, so the body boto3's before-sign
        // handler rewrites goes as a raw request.
        var body = new JsonObject
        {
            ["RequestItems"] = new JsonObject
            {
                [table] = new JsonArray(new JsonObject
                {
                    ["PutRequest"] = new JsonObject
                    {
                        ["Item"] = new JsonObject
                        {
                            ["pk"] = new JsonObject { ["S"] = "guarded" },
                            ["owner"] = new JsonObject { ["S"] = "second" },
                        },
                        ["ConditionExpression"] = Guard,
                    },
                }),
            },
        };
        var resp = await ctx.DynamoDbRaw("BatchWriteItem", body.ToJsonString());
        Ensure(resp.StatusCode == HttpStatusCode.OK, $"the batch put carrying a condition was refused: {resp.Body}");
        var unprocessed = resp.Json!.Value.GetProperty("UnprocessedItems");
        Ensure(
            unprocessed.ValueKind == JsonValueKind.Object && !unprocessed.EnumerateObject().Any(),
            $"the batch put carrying a condition came back unprocessed: {Py.Repr(unprocessed)}");
        var overwritten = await Read(ddb, table);
        Ensure(
            Py.Equal(overwritten, challenger),
            $"after a batch put carrying {Guard} the item reads {Py.Repr(overwritten)}; the condition is not " +
            $"evaluated in a batch, so the item must be the put item {Py.Repr(challenger)}");
    }

    private static Task<Dictionary<string, AttributeValue>?> Read(IAmazonDynamoDB ddb, string table) =>
        ddb.ConsistentItem(table, Item(("pk", S("guarded"))));
}
