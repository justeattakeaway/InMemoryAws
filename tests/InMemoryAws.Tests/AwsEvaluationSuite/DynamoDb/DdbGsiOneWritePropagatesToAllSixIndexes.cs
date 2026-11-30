// Translated from behavioral/dynamodb/check_ddb_gsi_one_write_propagates_to_all_six_indexes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-one-write-propagates-to-all-six-indexes</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiOneWritePropagatesToAllSixIndexes
{
    private const string Check = "ddb-gsi-one-write-propagates-to-all-six-indexes";

    /// <summary>
    /// One PutItem becomes queryable with the full item through each of six GSIs' own keys, and a
    /// DeleteItem withdraws it from all six.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-one-write-propagates-to-all-six-indexes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-fan-");
        await Seed(ctx, name);
        foreach (var index in Indexes)
        {
            var drained = await PollIndexCount(ddb, name, index.Name, Records.Count, timeoutSeconds: 180.0);
            Ensure(
                drained == Records.Count,
                $"index {Py.Repr(index.Name)} held {drained} of {Records.Count} seeded items; the fan-out below " +
                "is not evidence until every index has drained");
        }

        var fresh = new GsiRow("CONT099", "TASK099", "ESCALATED", 1700000099000, "user9@example.com", "CRITICAL", "Propagation probe");
        await ddb.PutItemAsync(name, ItemOf(fresh));
        var immediate = await ddb.GetItemAsync(new GetItemRequest { TableName = name, ConsistentRead = true, Key = KeyOf(fresh) });
        Ensure(
            Py.Equal(immediate.Item, ItemOf(fresh)),
            $"the base table reads back {Py.Repr(immediate.Item)} immediately after the write; the " +
            "strongly consistent base read is the control that proves the write landed at all");

        foreach (var index in Indexes)
        {
            var value = fresh.Value(index.Hash.Name);
            var typed = new AttributeValue();
            if (index.Hash.Type == "N")
            {
                typed.N = value;
            }
            else
            {
                typed.S = value;
            }

            var found = await PollQuery(ddb, name, index.Name, index.Hash.Name, typed, 1);
            Ensure(
                found == 1,
                $"index {Py.Repr(index.Name)} never returned the new item keyed on {index.Hash.Name}={ValueRepr(index, value)} within " +
                $"the window; it reported {found} matches");
            var page = await ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                IndexName = index.Name,
                KeyConditionExpression = $"{index.Hash.Name} = :key",
                ExpressionAttributeValues = Item((":key", typed)),
            });
            Ensure(
                Py.Equal(page.Items[0], ItemOf(fresh)),
                $"index {Py.Repr(index.Name)} returned {Py.Repr(page.Items[0])}, expected the whole item " +
                $"{Py.Repr(ItemOf(fresh))} -- every index projects ALL attributes");
        }

        await ddb.DeleteItemAsync(name, KeyOf(fresh));
        foreach (var index in Indexes)
        {
            var value = fresh.Value(index.Hash.Name);
            var typed = index.Hash.Type == "N" ? N(value) : S(value);
            var remaining = await PollQuery(ddb, name, index.Name, index.Hash.Name, typed, 0);
            Ensure(
                remaining == 0,
                $"index {Py.Repr(index.Name)} still returns {remaining} match(es) for {index.Hash.Name}={ValueRepr(index, value)} " +
                "after the base delete; a delete must withdraw from every index, not leave a tombstone");
        }

        var count = await Count(ddb, name);
        Ensure(
            count == Records.Count,
            $"the base table holds {count} items after the probe was deleted, expected " +
            $"the {Records.Count} seeded ones");
    }

    /// <summary>The Python's <c>{value!r}</c>: CreationTime is an int there, every other key a string.</summary>
    private static string ValueRepr(GsiIndex index, string value) => index.Hash.Type == "N" ? value : Py.Repr(value);

    /// <summary>Poll an index query to the expected match count. Returns the last count seen.</summary>
    private static Task<int> PollQuery(
        IAmazonDynamoDB ddb, string table, string index, string keyName, AttributeValue typed, int want, double timeoutS = 180.0) =>
        Poll(
            async () => (await ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                IndexName = index,
                Select = Select.COUNT,
                KeyConditionExpression = $"{keyName} = :key",
                ExpressionAttributeValues = Item((":key", typed)),
            })).Count ?? 0,
            n => n == want,
            timeoutS);
}
