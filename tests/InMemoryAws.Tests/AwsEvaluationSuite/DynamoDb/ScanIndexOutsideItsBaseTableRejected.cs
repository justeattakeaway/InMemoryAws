// Translated from behavioral/dynamodb/check_scan_index_outside_its_base_table_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.scan-index-outside-its-base-table-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScanIndexOutsideItsBaseTableRejected
{
    private const string Check = "scan-index-outside-its-base-table-rejected";
    private const string IndexSuffix = ".gsi";

    /// <summary>
    /// A global secondary index is scanned only together with its own base table: the index name on
    /// another table, or alone in place of a table name, is refused, while the pair serves the index.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.scan-index-outside-its-base-table-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var owner = FidelityContext.UniqueName("sim2real-gsiown-");
        var other = FidelityContext.UniqueName("sim2real-gsioth-");
        var index = FidelityContext.UniqueName("sim2real-byshade-") + IndexSuffix;
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = owner,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions =
            [
                new AttributeDefinition("pk", ScalarAttributeType.S),
                new AttributeDefinition("shade", ScalarAttributeType.S),
            ],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = index,
                    KeySchema = [new KeySchemaElement("shade", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, owner, waitMaxAttempts: 90));
        await ddb.CreateKeyedTable(other, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, other, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(owner, delaySeconds: 2, maxAttempts: 90);
        await ddb.WaitForTableExists(other, delaySeconds: 2, maxAttempts: 90);

        foreach (var (pk, shade) in new (string, string?)[] { ("teal-1", "teal"), ("ochre-1", "ochre"), ("bare-1", null) })
        {
            var item = Item(("pk", S(pk)));
            if (shade is not null)
            {
                item["shade"] = S(shade);
            }

            await ddb.PutItemAsync(owner, item);
        }

        await ddb.PutItemAsync(other, Item(("pk", S("lone-1")), ("shade", S("teal"))));
        HashSet<string> keyed = ["teal-1", "ochre-1"];
        var served = await IndexKeys(ddb, owner, index, keyed);
        Ensure(
            served.SetEquals(keyed),
            $"scanning the index with its base table returned keys {Py.Repr(Sorted(served))}; expected only " +
            $"the items carrying the index key {Py.Repr(Sorted(keyed))}");
        var ownerArn = (await ddb.DescribeTableAsync(owner)).Table.TableArn;
        var byArn = ((await ddb.ScanAsync(new ScanRequest { TableName = ownerArn, IndexName = index })).Items ?? [])
            .Select(i => i["pk"].S).ToHashSet();
        Ensure(
            byArn.SetEquals(keyed),
            $"the index scanned through its base table's ARN returned {Py.Repr(Sorted(byArn))}, " +
            $"expected {Py.Repr(Sorted(keyed))}");
        var otherItems = (await ddb.ScanAsync(new ScanRequest { TableName = other, ConsistentRead = true })).Items;
        Ensure(
            otherItems.Select(i => i["pk"].S).SequenceEqual(["lone-1"]),
            $"a plain scan of the second table returned {Py.Repr(otherItems)}, expected its one item");

        var (code, message) = (await Refusal(
            () => ddb.ScanAsync(new ScanRequest { TableName = other, IndexName = index }),
            result => $"expected the scan to be refused, but it returned {result}")).CodeAndMessage();
        message ??= "";
        Ensure(
            code == "ValidationException" &&
            message.StartsWith("The table does not have the specified index: ", StringComparison.Ordinal) &&
            message.EndsWith(IndexSuffix, StringComparison.Ordinal),
            $"scanning the index through a table that does not own it answered {Py.Repr(code)}, {Py.Repr(message)}");
        var got = (await Refusal(
            () => ddb.ScanAsync(new ScanRequest { TableName = index }),
            result => $"expected the scan to be refused, but it returned {result}")).CodeAndMessage();
        Ensure(
            got == ("ResourceNotFoundException", "Requested resource not found"),
            $"scanning the index name as though it were a table answered {Py.Repr(got)}");
        var again = await IndexKeys(ddb, owner, index, keyed);
        Ensure(
            again.SetEquals(keyed),
            $"after the refusals the index scan with its base table returned {Py.Repr(Sorted(again))}");
    }

    /// <summary>Partition keys an index scan returns, polled until they equal <paramref name="want"/> (index propagation).</summary>
    private static async Task<HashSet<string>> IndexKeys(IAmazonDynamoDB ddb, string table, string index, HashSet<string> want, double budgetSeconds = 90.0)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var request = new ScanRequest { TableName = table, IndexName = index };
            while (true)
            {
                var page = await ddb.ScanAsync(request);
                seen.UnionWith((page.Items ?? []).Select(item => item["pk"].S));
                if (page.LastEvaluatedKey is not { Count: > 0 })
                {
                    break;
                }

                request.ExclusiveStartKey = page.LastEvaluatedKey;
            }

            if (seen.SetEquals(want))
            {
                return seen;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail(
                    $"index {Py.Repr(index)} scan returned keys {Py.Repr(Sorted(seen))} for {budgetSeconds:0.0}s, " +
                    $"never {Py.Repr(Sorted(want))}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
