// Translated from behavioral/dynamodb/check_gsi_still_creating_refuses_query_and_scan.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.gsi-still-creating-refuses-query-and-scan</summary>
[Category("AwsEvaluationSuite")]
public sealed class GsiStillCreatingRefusesQueryAndScan
{
    private const string Check = "gsi-still-creating-refuses-query-and-scan";
    private const int Items = 50;
    private const string Index = "by-g";

    /// <summary>Bounds the wait for the GSI backfill over <see cref="Items"/> rows to reach ACTIVE.</summary>
    private const double IndexActiveDeadlineSeconds = 1200.0;

    /// <summary>
    /// A GSI added with UpdateTable cannot be queried or scanned while its IndexStatus is CREATING:
    /// both reads are refused as if the index did not exist, and it serves them once ACTIVE.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/GSI.OnlineOps.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.gsi-still-creating-refuses-query-and-scan")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-gsicr-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => ddb.DeleteTableAsync(table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);
        await Load(ddb, table);

        await ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("g", ScalarAttributeType.S)],
            GlobalSecondaryIndexUpdates =
            [
                new GlobalSecondaryIndexUpdate
                {
                    Create = new CreateGlobalSecondaryIndexAction
                    {
                        IndexName = Index,
                        KeySchema = [new KeySchemaElement("g", KeyType.HASH)],
                        Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                    },
                },
            ],
        });
        var status = (await IndexOf(ddb, table))!.IndexStatus?.Value;
        Ensure(status == "CREATING", $"right after UpdateTable the index is {Py.Repr(status)}, expected CREATING");
        Task<QueryResponse> Query() => ddb.QueryAsync(new QueryRequest
        {
            TableName = table,
            IndexName = Index,
            KeyConditionExpression = "g = :g",
            ExpressionAttributeValues = Item((":g", S("G"))),
            Select = Select.COUNT,
        });
        var noSuchIndex = ("ValidationException", $"The table does not have the specified index: {Index}");
        await ExpectError(Query, noSuchIndex);
        await ExpectError(() => ddb.ScanAsync(new ScanRequest { TableName = table, IndexName = Index, Select = Select.COUNT }), noSuchIndex);

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(BudgetSeconds(ctx, IndexActiveDeadlineSeconds));
        while ((await IndexOf(ddb, table))!.IndexStatus?.Value != "ACTIVE")
        {
            Ensure(FidelityTime.UtcNow < deadline, "the index never became ACTIVE");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var count = (await Query()).Count;
        Ensure(count == Items, $"the ACTIVE index counts {count} items for g=G, expected {Items}");
    }

    /// <summary>The check's <c>expect_error</c>: <paramref name="fn"/> raises exactly <paramref name="want"/>.</summary>
    private static async Task ExpectError<T>(Func<Task<T>> fn, (string Code, string Message) want)
        where T : class
    {
        var got = (await Refusal(fn, result => $"expected the call to be refused, but it succeeded: {result}")).CodeAndMessage();
        Ensure(got == want, $"expected {Py.Repr(want)}, got {Py.Repr(got)}");
    }

    /// <summary>The check's <c>_load</c>: the <see cref="Items"/> rows in BatchWriteItem calls of 25, resending unprocessed rows up to 10 times.</summary>
    private static async Task Load(IAmazonDynamoDB ddb, string table)
    {
        var rows = SeededTable.Puts(Enumerable.Range(0, Items).Select(i => Item(("pk", S($"k{i:000}")), ("g", S("G")))));
        for (var start = 0; start < rows.Count; start += 25)
        {
            Dictionary<string, List<WriteRequest>>? pending = new(StringComparer.Ordinal) { [table] = rows.Skip(start).Take(25).ToList() };
            for (var attempt = 0; attempt < 10; attempt++)
            {
                pending = (await ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = pending })).UnprocessedItems;
                if (pending is not { Count: > 0 })
                {
                    break;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0, 0.2 * Math.Pow(2, attempt))));
            }

            Ensure(pending is not { Count: > 0 }, $"BatchWriteItem left rows unprocessed after 10 attempts: {Py.Repr(pending)}");
        }
    }

    /// <summary>The check's <c>_budget_s</c>: <paramref name="capSeconds"/>, bounded by the time left less 5 s.</summary>
    private static double BudgetSeconds(FidelityContext ctx, double capSeconds) =>
        Math.Max(1.0, Math.Min(capSeconds, ctx.TimeLeftSeconds - 5.0));

    private static async Task<GlobalSecondaryIndexDescription?> IndexOf(IAmazonDynamoDB ddb, string table) =>
        ((await ddb.DescribeTableAsync(table)).Table.GlobalSecondaryIndexes ?? []).FirstOrDefault(g => g.IndexName == Index);
}
