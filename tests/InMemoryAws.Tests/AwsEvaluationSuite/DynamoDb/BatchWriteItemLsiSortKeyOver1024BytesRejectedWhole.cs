// Translated from behavioral/dynamodb/check_batch_write_item_lsi_sort_key_over_1024_bytes_rejected_whole.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-write-item-lsi-sort-key-over-1024-bytes-rejected-whole</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriteItemLsiSortKeyOver1024BytesRejectedWhole
{
    private const string Check = "batch-write-item-lsi-sort-key-over-1024-bytes-rejected-whole";

    /// <summary>
    /// One BatchWriteItem put whose String LSI sort key is 1025 bytes refuses the whole batch, so its
    /// valid neighbour is not written either; the same batch at 1024 bytes writes both items.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-write-item-lsi-sort-key-over-1024-bytes-rejected-whole")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-lsibw-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("shelf", KeyType.HASH), new KeySchemaElement("slot", KeyType.RANGE)],
            AttributeDefinitions =
            [
                new AttributeDefinition("shelf", ScalarAttributeType.S),
                new AttributeDefinition("slot", ScalarAttributeType.S),
                new AttributeDefinition("title", ScalarAttributeType.S),
            ],
            LocalSecondaryIndexes =
            [
                new LocalSecondaryIndex
                {
                    IndexName = "by-title",
                    KeySchema = [new KeySchemaElement("shelf", KeyType.HASH), new KeySchemaElement("title", KeyType.RANGE)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        Task<BatchWriteItemResponse> Batch(string shelf, string longTitle) => ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new()
            {
                [table] =
                [
                    new WriteRequest { PutRequest = new PutRequest { Item = Item(("shelf", S(shelf)), ("slot", S("a")), ("title", S("short"))) } },
                    new WriteRequest { PutRequest = new PutRequest { Item = Item(("shelf", S(shelf)), ("slot", S("b")), ("title", S(longTitle))) } },
                ],
            },
        });

        async Task<List<string>> Slots(string shelf) => [.. (await ddb.QueryAsync(new QueryRequest
        {
            TableName = table,
            KeyConditionExpression = "shelf = :s",
            ExpressionAttributeValues = Item((":s", S(shelf))),
            ConsistentRead = true,
        })).Items.Select(i => i["slot"].S)];

        var accepted = await Batch("left", new string('k', 1024));
        Ensure((accepted.UnprocessedItems?.Count ?? 0) == 0, $"the control batch left work unprocessed: {Py.Repr(accepted.UnprocessedItems)}");
        var left = await Slots("left");
        Ensure(left.SequenceEqual(["a", "b"]), $"the 1024-byte batch writes both items, got slots {Py.Repr(left)}");

        var got = (await Refusal(
            () => Batch("right", new string('z', 1025)),
            answer => $"the batch was expected to be refused but was accepted: {answer}")).CodeAndMessage();
        (string?, string?) expected = (
            "ValidationException",
            "One or more parameter values were invalid: Size limit exceeded for Index Key title " +
            "Actual Size: 1025 bytes Max Size: 1024 bytes IndexName: by-title");
        Ensure(got == expected, $"a 1025-byte LSI sort key in a batch: expected {Py.Repr(expected)}, got {Py.Repr(got)}");
        var right = await Slots("right");
        Ensure(right.Count == 0, $"the refused batch wrote items anyway: slots {Py.Repr(right)}");
    }
}
