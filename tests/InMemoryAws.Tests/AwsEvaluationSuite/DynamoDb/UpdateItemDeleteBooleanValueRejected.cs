// Translated from behavioral/dynamodb/check_update_item_delete_boolean_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-delete-boolean-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemDeleteBooleanValueRejected
{
    private const string Check = "update-item-delete-boolean-value-rejected";

    /// <summary>
    /// DELETE with a BOOL value is refused as a wrong operand type, against a stored String Set and
    /// a stored BOOL alike, and changes nothing; a String Set value removes exactly its members.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-delete-boolean-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-delbool-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: Math.Max(15, Math.Min(120, (int)((ctx.TimeLeftSeconds - 150) / 2))));

        var key = Item(("id", S("flags")));
        var seed = Item(("id", S("flags")), ("labels", SS("north", "south", "west")), ("enabled", Bool(true)));
        await ddb.PutItemAsync(table, seed);
        var deleteBool = (
            "ValidationException",
            "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for operator " +
            "or function; operator: DELETE, operand type: BOOL, typeSet: ALLOWED_FOR_DELETE_OPERAND");

        Func<Task<UpdateItemResponse>> Delete(string path, AttributeValue value) => () => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = $"DELETE {path} :v",
            ExpressionAttributeValues = Item((":v", value)),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        static string Accepted(string answer) => $"DELETE was expected to be refused, yet it answered {answer}";

        var got = await RefusedWith(Delete("labels", Bool(true)), Accepted);
        Ensure(Py.Equal(got, deleteBool), $"DELETE of a BOOL value from a String Set answered {Py.Repr(got)}");
        got = await RefusedWith(Delete("enabled", Bool(true)), Accepted);
        Ensure(Py.Equal(got, deleteBool), $"DELETE of a BOOL value from a stored BOOL answered {Py.Repr(got)}");

        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Sorted(stored.Keys), Sorted(seed.Keys)) && Py.Equal(stored["enabled"], Bool(true)),
            $"the refused DELETE updates changed the item to {Py.Repr(stored)}");
        Ensure(
            Py.Equal(Sorted(stored["labels"].SS), new[] { "north", "south", "west" }),
            $"the refused DELETE updates changed labels to {Py.Repr(stored["labels"])}");

        // The legal neighbour: a String Set value subtracts its members from the stored set.
        var left = (await Delete("labels", SS("south", "absent-member"))()).Attributes;
        Ensure(
            Py.Equal(Sorted(left["labels"].SS), new[] { "north", "west" }),
            $"DELETE of a String Set value returned labels={Py.Repr(left.GetValueOrDefault("labels"))}");
        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(Sorted(final["labels"].SS), new[] { "north", "west" }), $"labels read back {Py.Repr(final["labels"])}");
        Ensure(Py.Equal(final["enabled"], Bool(true)), $"enabled read back {Py.Repr(final["enabled"])}");
    }
}
