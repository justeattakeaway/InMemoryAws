// Translated from behavioral/dynamodb/check_update_item_remove_list_index_on_null_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-remove-list-index-on-null-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemRemoveListIndexOnNullAttributeRejected
{
    private const string Check = "update-item-remove-list-index-on-null-attribute-rejected";

    private const string PathRefused = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// REMOVE x[0] where x holds NULL is refused and leaves x NULL, while REMOVE of index 0 on
    /// a list attribute of the same item drops that element and shifts the rest down.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-remove-list-index-on-null-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-null-idx-");
        await ddb.CreateKeyedTable(table, "k", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 25));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("k", S("queue-a")));
        var steps = L(S("wash"), S("dry"), S("fold"));
        await ddb.PutItemAsync(table, Item(("k", S("queue-a")), ("pending", Null()), ("steps", steps)));

        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = "REMOVE pending[0]" }),
            answer => $"REMOVE was accepted: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException", PathRefused)),
            $"REMOVE pending[0] with pending NULL answered {Py.Repr(got)}, expected " +
            $"{Py.Repr(("ValidationException", PathRefused))}");
        var untouched = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(untouched, Item(("k", S("queue-a")), ("pending", Null()), ("steps", steps))),
            $"the refused REMOVE changed the item to {Py.Repr(untouched)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = "REMOVE steps[0]" });
        var shifted = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(shifted["steps"], L(S("dry"), S("fold"))),
            $"REMOVE steps[0] on a list left {Py.Repr(shifted["steps"])}");
        Ensure(Py.Equal(shifted["pending"], Null()), $"pending became {Py.Repr(shifted["pending"])}");
    }
}
