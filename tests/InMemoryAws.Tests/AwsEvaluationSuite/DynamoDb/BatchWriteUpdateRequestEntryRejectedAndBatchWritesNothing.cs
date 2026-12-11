// Translated from behavioral/dynamodb/check_batch_write_update_request_entry_rejected_and_batch_writes_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Net;
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-write-update-request-entry-rejected-and-batch-writes-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriteUpdateRequestEntryRejectedAndBatchWritesNothing
{
    private const string Check = "batch-write-update-request-entry-rejected-and-batch-writes-nothing";

    /// <summary>
    /// A BatchWriteItem entry that is an update rather than a put or delete is refused, and the
    /// put beside it in the same batch is not written; the same batch with only puts succeeds.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-write-update-request-entry-rejected-and-batch-writes-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwupd-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        await ddb.PutItemAsync(table, Item(("pk", S("sku-1")), ("stock", N("5"))));

        // The .NET SDK's WriteRequest has no UpdateRequest, so the body boto3's before-sign handler
        // rewrites (the first entry replaced by an update) goes as a raw request.
        var rewritten = new JsonObject
        {
            ["RequestItems"] = new JsonObject
            {
                [table] = new JsonArray(
                    new JsonObject
                    {
                        ["UpdateRequest"] = new JsonObject
                        {
                            ["Key"] = new JsonObject { ["pk"] = new JsonObject { ["S"] = "sku-1" } },
                            ["UpdateExpression"] = "SET stock = :s",
                            ["ExpressionAttributeValues"] = new JsonObject { [":s"] = new JsonObject { ["N"] = "9" } },
                        },
                    },
                    new JsonObject
                    {
                        ["PutRequest"] = new JsonObject
                        {
                            ["Item"] = new JsonObject
                            {
                                ["pk"] = new JsonObject { ["S"] = "sku-2" },
                                ["stock"] = new JsonObject { ["N"] = "1" },
                            },
                        },
                    }),
            },
        };
        var refused = await ctx.DynamoDbRaw("BatchWriteItem", rewritten.ToJsonString());
        Ensure(refused.StatusCode != HttpStatusCode.OK, $"the call was expected to be refused but returned {refused.Body}");
        var got = (refused.ErrorCode, refused.ErrorMessage);
        var want = (
            "ValidationException",
            "Supplied AttributeValue has more than one datatypes set, " +
            "must contain exactly one of the supported datatypes");
        Ensure(got == want, $"a batch holding an UpdateRequest entry gave {Py.Repr(got)}, expected {Py.Repr(want)}");
        Ensure(
            Py.Equal(await Read(ddb, table, "sku-1"), Item(("pk", S("sku-1")), ("stock", N("5")))),
            $"the refused batch changed sku-1 to {Py.Repr(await Read(ddb, table, "sku-1"))}");
        Ensure(
            await Read(ddb, table, "sku-2") is null,
            $"the refused batch still wrote its put entry: {Py.Repr(await Read(ddb, table, "sku-2"))}");

        List<WriteRequest> entries =
        [
            new(new PutRequest(Item(("pk", S("sku-1")), ("stock", N("9"))))),
            new(new PutRequest(Item(("pk", S("sku-2")), ("stock", N("1"))))),
        ];
        var output = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = new() { [table] = entries } });
        Ensure(
            output.UnprocessedItems is { Count: 0 },
            $"the put-only batch left {Py.Repr(output.UnprocessedItems)} unprocessed");
        Ensure(
            Py.Equal(await Read(ddb, table, "sku-1"), Item(("pk", S("sku-1")), ("stock", N("9")))),
            $"the put-only batch left sku-1 as {Py.Repr(await Read(ddb, table, "sku-1"))}");
        Ensure(
            Py.Equal(await Read(ddb, table, "sku-2"), Item(("pk", S("sku-2")), ("stock", N("1")))),
            $"the put-only batch left sku-2 as {Py.Repr(await Read(ddb, table, "sku-2"))}");
    }

    private static Task<Dictionary<string, AttributeValue>?> Read(IAmazonDynamoDB ddb, string table, string key) =>
        ddb.ConsistentItem(table, Item(("pk", S(key))));
}
