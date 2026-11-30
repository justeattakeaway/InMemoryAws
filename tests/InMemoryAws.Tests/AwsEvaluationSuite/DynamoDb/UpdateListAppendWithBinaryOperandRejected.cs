// Translated from behavioral/dynamodb/check_update_list_append_with_binary_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-list-append-with-binary-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateListAppendWithBinaryOperandRejected
{
    private const string Check = "update-list-append-with-binary-operand-rejected";

    /// <summary>
    /// list_append refuses a Binary operand stored in the item, in either argument position,
    /// and leaves the item untouched, while the same call on a List attribute appends.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-list-append-with-binary-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-lappend-bin-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(() => DropTableUntilGone(ctx, ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table never became ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("doc-1")));
        var stored = Item(
            ("id", S("doc-1")),
            ("payload", B([0x00, 0x10, 0xfe])),
            ("steps", L(S("first"))));
        await ddb.PutItemAsync(table, stored);
        var extra = Item((":more", L(S("second"))));
        var expected = ("ValidationException", WrongType);

        // The Binary attribute as the first list_append argument.
        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET payload = list_append(payload, :more)",
                ExpressionAttributeValues = extra,
            }),
            answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, expected),
            $"list_append(payload, :more) with payload stored as B answered {Py.Repr(got)}, " +
            $"expected {Py.Repr(expected)}");

        // The Binary attribute as the second list_append argument.
        got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET steps = list_append(steps, payload)",
            }),
            answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, expected),
            $"list_append(steps, payload) with payload stored as B answered {Py.Repr(got)}, " +
            $"expected {Py.Repr(expected)}");

        var afterRefusals = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(afterRefusals, stored),
            $"refused list_append updates changed the item: {Py.Repr(afterRefusals)}, expected {Py.Repr(stored)}");

        // Legal neighbour: the identical call shape on the List attribute appends.
        var resp = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET steps = list_append(steps, :more)",
            ExpressionAttributeValues = extra,
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        var wantSteps = L(S("first"), S("second"));
        Ensure(
            Py.Equal(resp.Attributes, Item(("steps", wantSteps))),
            $"list_append on the List attribute returned {Py.Repr(resp.Attributes)}, " +
            $"expected {{'steps': {Py.Repr(wantSteps)}}}");

        var final = await ddb.ConsistentItem(table, key);
        var want = new Dictionary<string, AttributeValue>(stored, StringComparer.Ordinal) { ["steps"] = wantSteps };
        Ensure(
            Py.Equal(final, want),
            $"after the accepted append the item reads {Py.Repr(final)}; payload must stay B and " +
            $"steps must be {Py.Repr(wantSteps)}");
    }

    private const string WrongType = "An operand in the update expression has an incorrect data type";
}
