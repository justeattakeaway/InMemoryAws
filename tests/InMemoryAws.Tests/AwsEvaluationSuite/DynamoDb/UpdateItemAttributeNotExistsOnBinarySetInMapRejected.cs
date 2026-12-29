// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_on_binary_set_in_map_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-on-binary-set-in-map-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsOnBinarySetInMapRejected
{
    private const string Check = "update-item-attribute-not-exists-on-binary-set-in-map-rejected";
    private static readonly byte[][] First = [[0x00, 0x01], [0xfe, 0xff]];
    private static readonly byte[][] Second = [[0x7f]];

    /// <summary>
    /// attribute_not_exists on a Binary Set held inside a Map is false, so a second guarded SET is
    /// refused and hands back the held bytes; on a sibling key that is absent the same guard applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-on-binary-set-in-map-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-nxbs-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("locker")));
        await ddb.PutItemAsync(table, Spread(key, ("safe", M())));

        Task<UpdateItemResponse> Place(
            string slot, byte[][] blobs, ReturnValue? returnValues = null, ReturnValuesOnConditionCheckFailure? onFailure = null) =>
            ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = $"SET safe.{slot} = :b",
                ConditionExpression = $"attribute_not_exists(safe.{slot})",
                ExpressionAttributeValues = Item((":b", BS([.. SortedBytes(blobs)]))),
                ReturnValues = returnValues,
                ReturnValuesOnConditionCheckFailure = onFailure,
            });

        var first = await Place("seals", First, returnValues: ReturnValue.UPDATED_NEW);
        var placed = SortedBytes(first.Attributes["safe"].M["seals"].BS);
        Ensure(Py.Equal(placed, First), $"the guarded SET into an empty map stored {Py.Repr(placed)}");

        var exc = await Refusal(
            () => Place("seals", Second, onFailure: ReturnValuesOnConditionCheckFailure.ALL_OLD),
            answer => $"the update was expected to be refused but was applied: {answer}");
        var err = exc.CodeAndMessage();
        Ensure(err == ConditionFailed, $"attribute_not_exists on a held Binary Set in a map answered {Py.Repr(err)}");
        var held = exc.OldItem();
        Ensure(
            held is not null && Py.Equal(SortedBytes(held["safe"].M["seals"].BS), First),
            $"the failed condition returned {Py.Repr(held)} as the item, expected the held Binary Set");

        var stored = (await ddb.ConsistentItem(table, key))!["safe"].M;
        Ensure(
            stored.Keys.ToHashSet().SetEquals(["seals"]) && Py.Equal(SortedBytes(stored["seals"].BS), First),
            $"a refused update still changed the map: {Py.Repr(stored)}");

        await Place("spare", Second);
        var final = (await ddb.ConsistentItem(table, key))!["safe"].M;
        Ensure(
            final.Keys.ToHashSet().SetEquals(["seals", "spare"]),
            $"the map holds {Py.Repr(Sorted(final.Keys))}, expected two keys");
        Ensure(
            Py.Equal(SortedBytes(final["seals"].BS), First) && Py.Equal(SortedBytes(final["spare"].BS), Second),
            $"the Binary Sets read back as {Py.Repr(final)}");
    }
}
