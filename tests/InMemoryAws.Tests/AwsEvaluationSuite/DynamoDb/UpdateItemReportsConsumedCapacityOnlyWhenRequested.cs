// Translated from behavioral/dynamodb/check_update_item_reports_consumed_capacity_only_when_requested.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-reports-consumed-capacity-only-when-requested</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemReportsConsumedCapacityOnlyWhenRequested
{
    private const string Check = "update-item-reports-consumed-capacity-only-when-requested";

    /// <summary>
    /// UpdateItem leaves ConsumedCapacity out unless ReturnConsumedCapacity asks for it: omitted
    /// when absent or NONE, the 1.0 aggregate for TOTAL, and the Table breakdown for INDEXES.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_UpdateItem.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-reports-consumed-capacity-only-when-requested")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-uicc-");
        var created = await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        Ensure(
            created.TableDescription.TableName == table,
            $"CreateTable described {Py.Repr(created.TableDescription.TableName)}, not {Py.Repr(table)}");
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        var unasked = await Bump(ddb, table);
        Ensure(
            unasked.ConsumedCapacity is null,
            $"UpdateItem without ReturnConsumedCapacity returned {Py.Repr(DynamoDbItemKeyChecks.Shown(unasked.ConsumedCapacity))}");
        Ensure(Hits(unasked) == "1", $"first update left hits at {Py.Repr(Hits(unasked))}, expected '1'");

        var declined = await Bump(ddb, table, ReturnConsumedCapacity.NONE);
        Ensure(
            declined.ConsumedCapacity is null,
            $"UpdateItem with ReturnConsumedCapacity=NONE returned {Py.Repr(DynamoDbItemKeyChecks.Shown(declined.ConsumedCapacity))}");
        Ensure(Hits(declined) == "2", $"second update left hits at {Py.Repr(Hits(declined))}, expected '2'");

        var total = await Bump(ddb, table, ReturnConsumedCapacity.TOTAL);
        Ensure(Hits(total) == "3", $"third update left hits at {Py.Repr(Hits(total))}, expected '3'");
        var totalCc = total.ConsumedCapacity;
        Ensure(totalCc is not null, "ReturnConsumedCapacity=TOTAL returned no ConsumedCapacity");
        Ensure(
            totalCc.TableName == table,
            $"TOTAL ConsumedCapacity names table {Py.Repr(totalCc.TableName)}, expected {Py.Repr(table)}");
        Ensure(
            totalCc.CapacityUnits == 1.0,
            $"a small-item update must cost 1.0 write unit, TOTAL reported {Py.Repr(totalCc.CapacityUnits)}");
        Ensure(
            totalCc.Table is null,
            $"TOTAL must carry no per-table breakdown, got {Py.Repr(DynamoDbItemKeyChecks.Shown(totalCc))}");

        var itemized = await Bump(ddb, table, ReturnConsumedCapacity.INDEXES);
        Ensure(Hits(itemized) == "4", $"fourth update left hits at {Py.Repr(Hits(itemized))}, expected '4'");
        var indexedCc = itemized.ConsumedCapacity;
        Ensure(indexedCc is not null, "ReturnConsumedCapacity=INDEXES returned no ConsumedCapacity");
        var shown = Py.Repr(DynamoDbItemKeyChecks.Shown(indexedCc));
        Ensure(
            indexedCc.TableName == table && indexedCc.CapacityUnits == 1.0,
            $"INDEXES aggregate was {shown}, expected table {Py.Repr(table)} at 1.0 units");
        Ensure(
            indexedCc.Table?.CapacityUnits == 1.0,
            $"INDEXES must charge the base table 1.0 units, breakdown was {Py.Repr(DynamoDbItemKeyChecks.Shown(indexedCc.Table))}");
        var stray = new List<string>();
        if (indexedCc.GlobalSecondaryIndexes is not null)
        {
            stray.Add("GlobalSecondaryIndexes");
        }

        if (indexedCc.LocalSecondaryIndexes is not null)
        {
            stray.Add("LocalSecondaryIndexes");
        }

        Ensure(stray.Count == 0, $"a table with no indexes reported index entries {Py.Repr(stray)}: {shown}");

        var stored = await ddb.ConsistentItem(table, Item(("id", S("tally"))));
        Ensure(
            Py.Equal(stored, Item(("id", S("tally")), ("hits", N("4")))),
            $"every update must apply whether or not capacity was reported; the item reads {Py.Repr(stored)}");
    }

    /// <summary>Add one to the counter item's tally and return the whole UpdateItem response.</summary>
    private static Task<UpdateItemResponse> Bump(IAmazonDynamoDB ddb, string table, ReturnConsumedCapacity? consumed = null) =>
        ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("id", S("tally"))),
            UpdateExpression = "ADD hits :one",
            ExpressionAttributeValues = Item((":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
            ReturnConsumedCapacity = consumed,
        });

    private static string Hits(UpdateItemResponse resp) => resp.Attributes["hits"].N;
}
