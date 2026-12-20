// Translated from behavioral/dynamodb/check_transact_write_items_lsi_sort_key_over_1024_bytes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-lsi-sort-key-over-1024-bytes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsLsiSortKeyOver1024BytesRejected
{
    private const string Check = "transact-write-items-lsi-sort-key-over-1024-bytes-rejected";

    /// <summary>
    /// A TransactWriteItems Put whose String LSI sort key is 1025 bytes cancels the transaction, naming
    /// a ValidationError for that action alone, and applies no write; at 1024 bytes it applies them all.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-lsi-sort-key-over-1024-bytes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-lsitx-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("team", KeyType.HASH), new KeySchemaElement("member", KeyType.RANGE)],
            AttributeDefinitions =
            [
                new AttributeDefinition("team", ScalarAttributeType.S),
                new AttributeDefinition("member", ScalarAttributeType.S),
                new AttributeDefinition("handle", ScalarAttributeType.S),
            ],
            LocalSecondaryIndexes =
            [
                new LocalSecondaryIndex
                {
                    IndexName = "by-handle",
                    KeySchema = [new KeySchemaElement("team", KeyType.HASH), new KeySchemaElement("handle", KeyType.RANGE)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        Task<TransactWriteItemsResponse> Transact(string team, string handle) => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem { Put = new Put { TableName = table, Item = Item(("team", S(team)), ("member", S("m1")), ("handle", S("ok"))) } },
                new TransactWriteItem { Put = new Put { TableName = table, Item = Item(("team", S(team)), ("member", S("m2")), ("handle", S(handle))) } },
            ],
        });

        async Task<List<string>> Members(string team) =>
            [.. (await ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                KeyConditionExpression = "team = :t",
                ExpressionAttributeValues = Item((":t", S(team))),
                ConsistentRead = true,
            })).Items.Select(r => r["member"].S)];

        await Transact("blue", new string('h', 1024));
        var blue = await Members("blue");
        Ensure(blue.SequenceEqual(["m1", "m2"]), $"the 1024-byte transaction applies both puts, got {Py.Repr(blue)}");

        var error = await Refusal(
            () => Transact("red", new string('w', 1025)),
            reply => $"the transaction should have been refused, it returned {reply}");
        var got = (error.Code, error.Message, error.BotoReasons());
        var expected = (
            "TransactionCanceledException",
            "Transaction cancelled, please refer cancellation reasons for specific reasons [None, ValidationError]",
            new List<Dictionary<string, object?>>
            {
                Reason("None"),
                Reason(
                    "ValidationError",
                    "One or more parameter values were invalid: Size limit exceeded for Index Key " +
                    "handle Actual Size: 1025 bytes Max Size: 1024 bytes IndexName: by-handle"),
            });
        Ensure(
            got.Code == expected.Item1 && got.Message == expected.Item2 && Py.Equal(got.Item3, expected.Item3),
            $"a 1025-byte LSI sort key in a transaction: expected {Py.Repr(expected)}, got {Py.Repr(got)}");
        var red = await Members("red");
        Ensure(red.Count == 0, $"the refused transaction applied writes: members {Py.Repr(red)}");
    }
}
