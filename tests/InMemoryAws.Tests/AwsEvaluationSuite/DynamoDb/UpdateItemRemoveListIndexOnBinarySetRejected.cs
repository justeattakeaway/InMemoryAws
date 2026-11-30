// Translated from behavioral/dynamodb/check_update_item_remove_list_index_on_binary_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-remove-list-index-on-binary-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemRemoveListIndexOnBinarySetRejected
{
    private const string Check = "update-item-remove-list-index-on-binary-set-rejected";

    private const string BadPath = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// REMOVE with a list index on a Binary Set attribute is refused as an invalid document path and
    /// leaves the set intact, while the same REMOVE on a List removes the element and shifts the rest.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-remove-list-index-on-binary-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bsidx-");
        var waitS = Math.Max(30.0, ctx.TimeLeftSeconds - 60.0);

        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: Math.Max(1, (int)(waitS / 2))));
        await ddb.UntilActive(table, waitS, status => $"table status {Py.Repr(status)} after {waitS:F0}s, expected ACTIVE");

        var key = Item(("pk", S("blob-holder")));
        var original = Item(
            ("pk", S("blob-holder")),
            ("chunks", BS([0x0a], [0x0b], [0x0c])),
            ("frames", L(B([0x0a]), B([0x0b]), B([0x0c]))));
        await ddb.PutItemAsync(table, original);

        // Legal neighbour: the same index form on a List attribute removes that element.
        await ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = "REMOVE frames[0]" });
        var shifted = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(shifted["frames"], L(B([0x0b]), B([0x0c]))),
            $"REMOVE frames[0] on a List left {Py.Repr(shifted["frames"])}, expected the two later " +
            "elements shifted down");

        foreach (var expr in new[] { "REMOVE chunks[0]", "REMOVE chunks[2]", "REMOVE frames[0], chunks[1]" })
        {
            var got = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = expr }),
                answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal(got, ("ValidationException", BadPath)),
                $"{Py.Repr(expr)} with chunks stored as BS answered {Py.Repr(got)}, expected " +
                $"('ValidationException', {Py.Repr(BadPath)})");
        }

        var item = await ddb.ConsistentItem(table, key);
        Ensure(item is not null, "the item vanished after the refused updates");
        Ensure(
            Py.Equal(SortedBytes(item["chunks"].BS), new byte[][] { [0x0a], [0x0b], [0x0c] }),
            $"chunks after the refused index REMOVEs is {Py.Repr(item["chunks"])}, expected the three bytes intact");
        Ensure(
            Py.Equal(item["frames"], L(B([0x0b]), B([0x0c]))),
            $"frames after a refused multi-action update is {Py.Repr(item["frames"])}; no action may apply");

        // A set loses members by value through DELETE, and the whole attribute through REMOVE.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE chunks :gone",
            ExpressionAttributeValues = Item((":gone", BS([0x0a]))),
        });
        var after = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(SortedBytes(after["chunks"].BS), new byte[][] { [0x0b], [0x0c] }),
            $"DELETE chunks of one member left {Py.Repr(after["chunks"])}, expected the other two");
        await ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = "REMOVE chunks" });
        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(!final.ContainsKey("chunks"), $"REMOVE chunks left the attribute in place: {Py.Repr(final)}");
    }
}
