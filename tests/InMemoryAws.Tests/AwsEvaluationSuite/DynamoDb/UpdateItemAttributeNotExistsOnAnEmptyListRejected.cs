// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_on_an_empty_list_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-on-an-empty-list-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsOnAnEmptyListRejected
{
    private const string Check = "update-item-attribute-not-exists-on-an-empty-list-rejected";

    /// <summary>
    /// An empty list is a present attribute, so attribute_not_exists on it refuses the UpdateItem
    /// and leaves the item as it was; once the list is removed, the identical guarded write applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-on-an-empty-list-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-anl-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(table, BudgetSeconds(ctx), status => $"table {Py.Repr(table)} still {Py.Repr(status)} when the wait ran out");

        var key = Item(("pk", S("queue-1")));
        var original = Item(("pk", S("queue-1")), ("steps", L()), ("owner", S("ops")));
        await ddb.PutItemAsync(table, original);

        Task<UpdateItemResponse> Seed() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET steps = :first",
            ConditionExpression = "attribute_not_exists(steps)",
            ExpressionAttributeValues = Item((":first", L(S("boot")))),
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            ReturnValues = ReturnValue.ALL_NEW,
        });

        var exc = await Refusal(Seed, answer => $"the call was expected to be refused but returned {answer}");
        var got = exc.CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"attribute_not_exists on the empty list answered {Py.Repr(got)}");
        Ensure(
            Py.Equal(exc.OldItem(), original),
            $"the refusal carried {Py.Repr(exc.OldItem())}, expected the item as stored");

        var afterRefusal = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(afterRefusal, original), $"the refused write changed the item to {Py.Repr(afterRefusal)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = "REMOVE steps" });
        var applied = await Seed();
        Ensure(
            Py.Equal(applied.Attributes, Item(("pk", S("queue-1")), ("steps", L(S("boot"))), ("owner", S("ops")))),
            $"the guarded write after REMOVE returned {Py.Repr(applied.Attributes)}");

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(final.GetValueOrDefault("steps"), L(S("boot"))),
            $"steps read back as {Py.Repr(final.GetValueOrDefault("steps"))} after the guarded write applied");
    }
}
