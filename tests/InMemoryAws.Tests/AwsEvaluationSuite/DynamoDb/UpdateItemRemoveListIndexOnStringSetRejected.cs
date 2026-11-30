// Translated from behavioral/dynamodb/check_update_item_remove_list_index_on_string_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-remove-list-index-on-string-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemRemoveListIndexOnStringSetRejected
{
    private const string Check = "update-item-remove-list-index-on-string-set-rejected";

    private const string InvalidPath = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// `REMOVE s[0]` on a String Set is refused as an invalid document path and leaves the item as it
    /// was, while the same index removes from a List and `DELETE` removes a member of the set.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-remove-list-index-on-string-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-rm-ss-");
        await ddb.CreateKeyedTable(table, "k", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        var pollDeadlineS = Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 90.0));
        await ddb.UntilActive(table, pollDeadlineS, _ => $"table not ACTIVE after {pollDeadlineS:F0}s");

        var key = Item(("k", S("row")));
        var original = Item(
            ("k", S("row")),
            ("colors", SS("amber", "cobalt", "olive")),
            ("steps", L(S("first"), S("second"), S("third"))));
        await ddb.PutItemAsync(table, original);

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = "REMOVE colors[0]" }),
            answer => $"the update was accepted, answering {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", InvalidPath)),
            $"REMOVE colors[0] on a String Set answered {Py.Repr(code)} {Py.Repr(message)}, " +
            $"expected ValidationException {Py.Repr(InvalidPath)}");

        var untouched = (await ddb.ConsistentItem(table, key))!;
        var colors = untouched["colors"];
        Ensure(
            Py.Equal(Py.Boto(colors).Keys.ToList(), new[] { "SS" }) && Py.Equal(Sorted(colors.SS), new[] { "amber", "cobalt", "olive" }),
            $"the refused REMOVE changed the set to {Py.Repr(colors)}");
        Ensure(
            Py.Equal(Sorted(untouched.Keys), Sorted(original.Keys)) && Py.Equal(untouched["steps"], original["steps"]),
            $"the refused REMOVE changed the item to {Py.Repr(untouched)}");

        // The legal neighbour: the same index form on a List removes the element and shifts the rest.
        var shifted = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "REMOVE steps[0]",
            ReturnValues = ReturnValue.ALL_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(shifted["steps"], L(S("second"), S("third"))),
            $"REMOVE steps[0] on a List left steps={Py.Repr(shifted.GetValueOrDefault("steps"))}, expected second and third");

        // Removing a member of the set is DELETE with a subset.
        var trimmed = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE colors :gone",
            ExpressionAttributeValues = Item((":gone", SS("amber"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(Sorted(trimmed.GetValueOrDefault("colors")?.SS), new[] { "cobalt", "olive" }),
            $"DELETE colors :gone returned {Py.Repr(trimmed)}, expected cobalt and olive");

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Sorted(final["colors"].SS), new[] { "cobalt", "olive" }) && Py.Equal(final["steps"], shifted["steps"]),
            $"a consistent read after the legal updates returned {Py.Repr(final)}");
    }
}
