// Translated from behavioral/dynamodb/check_ddb_wf_get_item_missing_sort_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-get-item-missing-sort-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfGetItemMissingSortKeyRejected
{
    private const string Check = "ddb-wf-get-item-missing-sort-key-rejected";

    /// <summary>
    /// GetItem with only the partition key of a composite-key table is rejected outright, not answered with a partial match or an empty response indistinguishable from a real miss.
    /// The rejection leaves no trace -- the table still holds every seeded item -- and a genuine miss on a full key still reads back cleanly, which is what makes this a schema check and not a disguised miss.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-get-item-missing-sort-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-pkey-");

        var (code, message) = await Error(() => ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Item(("id", S("web-001"))) }));
        const string expectedMessage = "The provided key element does not match the schema";
        Ensure(
            (code, message) == ("ValidationException", expectedMessage),
            $"GetItem with a partial key raised {ErrorRepr((code, message))}, expected " +
            $"('ValidationException', {Py.Repr(expectedMessage)}) -- an empty response would be " +
            "indistinguishable from a real miss");

        // The effect is absent: no item leaked out of the rejected read, and none was consumed.
        var count = (await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.COUNT, ConsistentRead = true })).Count;
        Ensure(count == Rows.Count, $"the table no longer holds {Rows.Count} items after the rejected GetItem");

        // Positive control 1: the FULL composite key resolves the item.
        var full = await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            ConsistentRead = true,
            Key = Item(("id", S("web-001")), ("timestamp", S("2024-01-15T10:00:00Z"))),
        });
        Ensure(
            full.Item?["workflowId"].S == "wf-alpha",
            $"the full-key control read back {Py.Repr(full.Item)}, expected the seeded wf-alpha item");
        // Positive control 2: a full key that does not exist is a MISS, not an error.
        var miss = await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            ConsistentRead = true,
            Key = Item(("id", S("web-001")), ("timestamp", S("1999-01-01T00:00:00Z"))),
        });
        Ensure(
            miss.Item is null,
            $"a well-formed key for an absent item returned {Py.Repr(miss.Item)}; a miss must be an " +
            "absent Item, which is what makes the rejection above a SCHEMA check and not a miss");
    }
}
