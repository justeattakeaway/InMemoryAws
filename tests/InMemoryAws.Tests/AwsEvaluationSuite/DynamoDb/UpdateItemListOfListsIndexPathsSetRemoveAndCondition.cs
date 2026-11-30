// Translated from behavioral/dynamodb/check_update_item_list_of_lists_index_paths_set_remove_and_condition.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-list-of-lists-index-paths-set-remove-and-condition</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemListOfListsIndexPathsSetRemoveAndCondition
{
    private const string Check = "update-item-list-of-lists-index-paths-set-remove-and-condition";

    private const string BadPath = "The document path provided in the update expression is invalid for update";
    private const string CondFailed = "The conditional request failed";

    /// <summary>
    /// Two-level list index paths in a List attribute are accepted by SET, REMOVE and a condition:
    /// an in-range index replaces, a past-the-end index appends, REMOVE shifts the inner list, and a
    /// condition on them refuses the update when the stored element or inner-list size differs.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-list-of-lists-index-paths-set-remove-and-condition")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-gridpath-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: Math.Max(5, (int)(WaitBudget(ctx) / 2)))());
        await ddb.WaitForTableExists(table, delaySeconds: 1, maxAttempts: (int)WaitBudget(ctx));

        var key = Item(("pk", S("board")));
        await ddb.PutItemAsync(table, Item(("pk", S("board")), ("grid", L(Strings("a", "b"), Strings("c")))));

        var outAttributes = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET grid[1][0] = :x",
            ExpressionAttributeValues = Item((":x", S("x"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(outAttributes, Item(("grid", L(Strings("x"))))),
            $"SET grid[1][0] returned {Py.Repr(outAttributes)}, expected only the touched element grid[1][0]='x'");

        // An index past the end of the inner list appends there instead of padding it.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET grid[0][7] = :y",
            ExpressionAttributeValues = Item((":y", S("y"))),
        });
        await ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = "REMOVE grid[0][0]" });

        var before = L(Strings("b", "y"), Strings("x"));
        // The same two-level condition is evaluated against the stored item: a stale element value
        // or a stale inner-list size fails it and the SET is not applied.
        foreach (var (staleX, staleSize) in new[] { ("c", "2"), ("x", "3") })
        {
            var (code, message) = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = "SET grid[1][1] = :z",
                    ConditionExpression = "grid[1][0] = :x AND size(grid[0]) = :two",
                    ExpressionAttributeValues = Item((":x", S(staleX)), (":z", S("z")), (":two", N(staleSize))),
                }),
                answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal((code, message), ("ConditionalCheckFailedException", CondFailed)),
                $"a condition grid[1][0] = {Py.Repr(staleX)} AND size(grid[0]) = {staleSize} answered " +
                $"{Py.Repr((code, message))}, expected {Py.Repr(("ConditionalCheckFailedException", CondFailed))}");
            var held = (await ddb.ConsistentItem(table, key))!["grid"];
            Ensure(
                Py.Equal(held, before),
                $"the update refused by its condition left grid as {Py.Repr(held)}, expected {Py.Repr(before)}");
        }

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET grid[1][1] = :z",
            ConditionExpression = "grid[1][0] = :x AND size(grid[0]) = :two",
            ExpressionAttributeValues = Item((":x", S("x")), (":z", S("z")), (":two", N("2"))),
        });

        var expected = L(Strings("b", "y"), Strings("x", "z"));
        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(item["grid"], expected),
            $"after SET/REMOVE through two-level indexes grid is {Py.Repr(item["grid"])}, expected {Py.Repr(expected)}");

        var picked = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = key,
            ConsistentRead = true,
            ProjectionExpression = "grid[1][1], grid[0][0]",
        })).Item;
        var wantPicked = Item(("grid", L(Strings("b"), Strings("z"))));
        Ensure(
            Py.Equal(picked, wantPicked),
            $"projecting grid[1][1], grid[0][0] read {Py.Repr(picked)}, expected {Py.Repr(wantPicked)}");

        // Neighbour: a map-key step on an element that is itself a List is not a valid update path.
        var refusal = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET grid[1].k = :v",
                ExpressionAttributeValues = Item((":v", S("v"))),
            }),
            answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(refusal, ("ValidationException", BadPath)),
            $"SET grid[1].k on a List element answered {Py.Repr(refusal)}, " +
            $"expected {Py.Repr(("ValidationException", BadPath))}");
        var after = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(after["grid"], expected),
            $"the refused map-key update changed grid to {Py.Repr(after["grid"])}, expected {Py.Repr(expected)}");
    }

    /// <summary>The check's <c>_strings</c>: a List of Strings.</summary>
    private static AttributeValue Strings(params string[] values) => L([.. values.Select(S)]);
}
