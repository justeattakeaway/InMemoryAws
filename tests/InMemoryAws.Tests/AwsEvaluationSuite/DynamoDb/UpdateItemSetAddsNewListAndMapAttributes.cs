// Translated from behavioral/dynamodb/check_update_item_set_adds_new_list_and_map_attributes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-set-adds-new-list-and-map-attributes</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemSetAddsNewListAndMapAttributes
{
    private const string Check = "update-item-set-adds-new-list-and-map-attributes";

    /// <summary>
    /// UpdateItem SET adds a new List and a new Map attribute to a stored item and to an absent one;
    /// UPDATED_NEW returns exactly those two, and their nested paths are then readable and writable.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-set-adds-new-list-and-map-attributes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-setlm-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        var shelf = L(S("anvil"), N("7"), M(("grade", S("b"))));
        var notes = M(("origin", S("north")), ("batches", L(N("1"), N("2"))));

        await ddb.PutItemAsync(table, Item(("pk", S("crate")), ("label", S("iron"))));

        var returned = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("crate"))),
            UpdateExpression = "SET shelf = :shelf, notes = :notes",
            ExpressionAttributeValues = Item((":shelf", shelf), (":notes", notes)),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(returned, Item(("shelf", shelf), ("notes", notes))),
            $"UPDATED_NEW should hold exactly the new shelf list and notes map, got {Py.Repr(returned)}");

        var whole = await Stored(ddb, table, "crate");
        var expected = Item(("pk", S("crate")), ("label", S("iron")), ("shelf", shelf), ("notes", notes));
        Ensure(Py.Equal(whole, expected), $"the stored item after SET should be {Py.Repr(expected)}, got {Py.Repr(whole)}");

        var projected = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("crate"))),
            ConsistentRead = true,
            ProjectionExpression = "shelf[2].grade, notes.batches[1]",
        })).Item;
        var want = Item(
            ("shelf", L(M(("grade", S("b"))))),
            ("notes", M(("batches", L(N("2"))))));
        Ensure(
            Py.Equal(projected, want),
            $"nested paths into the new attributes should project {Py.Repr(want)}, got {Py.Repr(projected)}");

        var nested = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("crate"))),
            UpdateExpression = "SET notes.batches[2] = :three, shelf[2].grade = :a",
            ExpressionAttributeValues = Item((":three", N("3")), (":a", S("a"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        var wantNested = Item(
            ("notes", M(("batches", L(N("3"))))),
            ("shelf", L(M(("grade", S("a"))))));
        Ensure(
            Py.Equal(nested, wantNested),
            $"UPDATED_NEW for the nested writes should hold only the touched leaves {Py.Repr(wantNested)}, " +
            $"got {Py.Repr(nested)}");
        var afterNested = (await Stored(ddb, table, "crate"))!;
        Ensure(
            Py.Equal(afterNested["notes"], M(("origin", S("north")), ("batches", L(N("1"), N("2"), N("3"))))),
            $"notes after the nested append should end in batches [1, 2, 3], got {Py.Repr(afterNested["notes"])}");
        Ensure(
            Py.Equal(afterNested["shelf"], L(S("anvil"), N("7"), M(("grade", S("a"))))),
            $"shelf after the nested write should carry grade 'a', got {Py.Repr(afterNested["shelf"])}");

        Ensure(await Stored(ddb, table, "bin") is null, "the key 'bin' must not exist before the upsert");
        var upserted = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("bin"))),
            UpdateExpression = "SET shelf = :shelf, notes = :notes",
            ExpressionAttributeValues = Item((":shelf", shelf), (":notes", notes)),
            ReturnValues = ReturnValue.ALL_NEW,
        })).Attributes;
        var wantBin = Item(("pk", S("bin")), ("shelf", shelf), ("notes", notes));
        Ensure(Py.Equal(upserted, wantBin), $"SET on an absent key should create {Py.Repr(wantBin)}, got {Py.Repr(upserted)}");
        var storedBin = await Stored(ddb, table, "bin");
        Ensure(Py.Equal(storedBin, wantBin), $"GetItem of the upserted key should read {Py.Repr(wantBin)}, got {Py.Repr(storedBin)}");
    }

    private static Task<Dictionary<string, AttributeValue>?> Stored(IAmazonDynamoDB ddb, string table, string key) =>
        ddb.ConsistentItem(table, Item(("pk", S(key))));
}
