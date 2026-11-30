// Translated from behavioral/dynamodb/check_update_item_if_not_exists_keeps_stored_list_and_seeds_absent_one.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-if-not-exists-keeps-stored-list-and-seeds-absent-one</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemIfNotExistsKeepsStoredListAndSeedsAbsentOne
{
    private const string Check = "update-item-if-not-exists-keeps-stored-list-and-seeds-absent-one";

    /// <summary>
    /// SET with if_not_exists on a List attribute keeps a stored list as it was and evaluates to
    /// the fallback list only where the attribute or the whole item is absent, also inside list_append.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-if-not-exists-keeps-stored-list-and-seeds-absent-one")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ine-list-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var storedList = L(S("alpha"), N("1"));
        await ddb.PutItemAsync(table, Item(("pk", S("row-1")), ("history", storedList)));

        var fallback = L(S("seed"));
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("row-1"))),
            UpdateExpression = "SET history = if_not_exists(history, :fb), backlog = if_not_exists(backlog, :fb)",
            ExpressionAttributeValues = Item((":fb", fallback)),
        });
        var item = await StoredItem(ddb, table, "row-1");
        Ensure(
            Py.Equal(item.GetValueOrDefault("history"), storedList),
            $"if_not_exists must evaluate to the stored list {Py.Repr(storedList)}, item became {Py.Repr(item)}");
        Ensure(
            Py.Equal(item.GetValueOrDefault("backlog"), fallback),
            $"if_not_exists on an absent attribute must store the fallback {Py.Repr(fallback)}, got {Py.Repr(item)}");

        // The fallback's type is irrelevant once the path exists: the stored list is the result.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("row-1"))),
            UpdateExpression = "SET history = if_not_exists(history, :text)",
            ExpressionAttributeValues = Item((":text", S("not-a-list"))),
        });
        item = await StoredItem(ddb, table, "row-1");
        Ensure(
            Py.Equal(item.GetValueOrDefault("history"), storedList),
            $"a String fallback must not replace the stored list {Py.Repr(storedList)}, item became {Py.Repr(item)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("row-1"))),
            UpdateExpression =
                "SET history = list_append(if_not_exists(history, :none), :more), " +
                "fresh = list_append(if_not_exists(fresh, :none), :more)",
            ExpressionAttributeValues = Item((":none", L()), (":more", L(S("beta")))),
        });
        item = await StoredItem(ddb, table, "row-1");
        var wantHistory = L(S("alpha"), N("1"), S("beta"));
        Ensure(
            Py.Equal(item.GetValueOrDefault("history"), wantHistory),
            $"appending to if_not_exists of a stored list must give {Py.Repr(wantHistory)}, got {Py.Repr(item)}");
        Ensure(
            Py.Equal(item.GetValueOrDefault("fresh"), L(S("beta"))),
            $"appending to the empty fallback of an absent list must give one element, got {Py.Repr(item)}");

        // On an item that does not exist yet the attribute is absent, so the fallback creates it.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("row-2"))),
            UpdateExpression = "SET history = if_not_exists(history, :fb)",
            ExpressionAttributeValues = Item((":fb", fallback)),
        });
        var created = await StoredItem(ddb, table, "row-2");
        Ensure(
            Py.Equal(created, Item(("pk", S("row-2")), ("history", fallback))),
            $"UpdateItem on an absent item must create it holding only the fallback list, got {Py.Repr(created)}");
    }

    /// <summary>The check's <c>_stored</c>: a consistent read, failing when there is no item.</summary>
    private static async Task<Dictionary<string, AttributeValue>> StoredItem(IAmazonDynamoDB ddb, string table, string key)
    {
        var item = await ddb.ConsistentItem(table, Item(("pk", S(key))));
        Ensure(item is not null, $"GetItem found no item under key {Py.Repr(key)}: {Py.Repr(item)}");
        return item;
    }
}
