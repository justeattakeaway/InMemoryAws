// Translated from behavioral/dynamodb/check_update_delete_set_members_from_boolean_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-delete-set-members-from-boolean-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateDeleteSetMembersFromBooleanAttributeRejected
{
    private const string Check = "update-delete-set-members-from-boolean-attribute-rejected";

    /// <summary>
    /// DELETE in an update expression subtracts members only from a set: aimed at a BOOL attribute it
    /// is a ValidationException that applies no action of the expression, while DELETE on a String Set works.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-delete-set-members-from-boolean-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-delbool-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 45.0),
            status => $"table {Py.Repr(table)} still {Py.Repr(status)} when the wait ran out");

        var key = Item(("id", S("flags")));
        var original = Item(
            ("id", S("flags")),
            ("enabled", Bool(true)),
            ("colors", SS("red", "green", "blue")),
            ("note", S("before")));
        await ddb.PutItemAsync(table, original);

        // The refused expression also carries a SET and a legal DELETE: none of them may land.
        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET note = :after DELETE enabled :drop, colors :drop",
                ExpressionAttributeValues = Item((":after", S("after")), (":drop", SS("red"))),
            }),
            answer => $"the update was expected to be refused but was applied: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", IncorrectOperandType)),
            $"DELETE on a BOOL attribute answered {Py.Repr((code, message))}");
        var unchanged = (await ddb.ConsistentItem(table, key))!;

        // A set's member order is not part of its value, so compare the String Set as a set.
        Ensure(
            Py.Equal(WithSortedSets(unchanged), WithSortedSets(original)),
            $"the refused update must leave the item exactly as written, got {Py.Repr(unchanged)}");

        // Legal neighbour: the same DELETE aimed only at the String Set is applied.
        var output = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET note = :after DELETE colors :drop",
            ExpressionAttributeValues = Item((":after", S("after")), (":drop", SS("red"))),
            ReturnValues = ReturnValue.ALL_NEW,
        });
        Ensure(
            Py.Equal(Sorted(output.Attributes["colors"].SS), new[] { "blue", "green" }),
            $"DELETE of 'red' from the String Set returned {Py.Repr(output.Attributes.GetValueOrDefault("colors"))}");
        var after = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(Sorted(after["colors"].SS), new[] { "blue", "green" }), $"stored colors are {Py.Repr(after["colors"])}");
        Ensure(Py.Equal(after["note"], S("after")), $"the SET beside the legal DELETE gave note {Py.Repr(after["note"])}");
        Ensure(Py.Equal(after["enabled"], Bool(true)), $"the BOOL attribute changed to {Py.Repr(after["enabled"])}");
    }
}
