// Translated from behavioral/dynamodb/check_scan_gsi_named_without_its_base_table_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.scan-gsi-named-without-its-base-table-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScanGsiNamedWithoutItsBaseTableRejected
{
    private const string Check = "scan-gsi-named-without-its-base-table-rejected";

    // Rows written to the base table; only those carrying "region" appear in the sparse index.
    private static readonly (string OrderId, string? Region)[] Rows =
    [
        ("order-1", "north"),
        ("order-2", "south"),
        ("order-3", null),
    ];

    /// <summary>
    /// A Scan of a global secondary index names the base table and the index: with both it reads
    /// the sparse index, while naming the index alone as TableName is refused as a missing table.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.scan-gsi-named-without-its-base-table-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-scangsi-");
        var index = FidelityContext.UniqueName("sim2real-byregion-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions =
            [
                new AttributeDefinition("orderId", ScalarAttributeType.S),
                new AttributeDefinition("region", ScalarAttributeType.S),
            ],
            KeySchema = [new KeySchemaElement("orderId", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = index,
                    KeySchema = [new KeySchemaElement("region", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        foreach (var (orderId, region) in Rows)
        {
            var item = Item(("orderId", S(orderId)));
            if (region is not null)
            {
                item["region"] = S(region);
            }

            await ddb.PutItemAsync(table, item);
        }

        // The index is updated asynchronously; poll until the two indexed rows are visible.
        List<string> want = ["order-1", "order-2"];
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Math.Min(120.0, Math.Max(10.0, ctx.TimeLeftSeconds - 60.0)));
        while (true)
        {
            var seen = await IndexScanIds(ddb, table, index);
            if (seen.SequenceEqual(want))
            {
                break;
            }

            Ensure(
                FidelityTime.UtcNow < deadline,
                $"a Scan naming the table and its index returned {Py.Repr(seen)}, expected {Py.Repr(want)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        var (code, message) = (await Refusal(
            () => ddb.ScanAsync(new ScanRequest { TableName = index }),
            result => $"the call was expected to be refused but returned {result}")).CodeAndMessage();
        Ensure(
            (code, message) == ("ResourceNotFoundException", "Requested resource not found"),
            $"a Scan naming only the index as TableName gave {Py.Repr((code, message))}");

        // The refusal reads nothing and creates nothing: no table carries the index's name.
        (code, message) = (await Refusal(
            () => ddb.DescribeTableAsync(index),
            result => $"the call was expected to be refused but returned {result}")).CodeAndMessage();
        message ??= "";
        Ensure(code == "ResourceNotFoundException", $"DescribeTable of the index name gave {Py.Repr(code)}");
        Ensure(
            message.StartsWith("Requested resource not found: Table: ", StringComparison.Ordinal) &&
            message.EndsWith(" not found", StringComparison.Ordinal),
            $"DescribeTable of the index name gave the message {Py.Repr(message)}");
        var @base = await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true });
        var baseIds = Sorted(@base.Items.Select(item => item["orderId"].S));
        Ensure(
            baseIds.SequenceEqual(["order-1", "order-2", "order-3"]),
            $"a Scan of the base table alone returned {Py.Repr(baseIds)}, expected all three rows");
    }

    /// <summary>Partition keys a full Scan of <paramref name="index"/> on <paramref name="table"/> returns, following LastEvaluatedKey.</summary>
    private static async Task<List<string>> IndexScanIds(IAmazonDynamoDB ddb, string table, string index)
    {
        var ids = new List<string>();
        Dictionary<string, AttributeValue>? start = null;
        while (true)
        {
            var request = new ScanRequest { TableName = table, IndexName = index };
            if (start is { Count: > 0 })
            {
                request.ExclusiveStartKey = start;
            }

            var page = await ddb.ScanAsync(request);
            ids.AddRange((page.Items ?? []).Select(item => item["orderId"].S));
            start = page.LastEvaluatedKey;
            if (start is not { Count: > 0 })
            {
                return Sorted(ids);
            }
        }
    }
}
