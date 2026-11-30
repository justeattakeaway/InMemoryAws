// Translated from behavioral/dynamodb/check_update_item_size_condition_caps_list_length_on_append.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-size-condition-caps-list-length-on-append</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemSizeConditionCapsListLengthOnAppend
{
    private const string Check = "update-item-size-condition-caps-list-length-on-append";

    /// <summary>
    /// size() on a List attribute counts its elements, so a size(...) &lt; :cap condition lets
    /// list_append grow the list to the cap and refuses the append past it, leaving the list as is.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-size-condition-caps-list-length-on-append")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-sizecap-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: Math.Max(5, (int)(Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 10)) / 2)))());
        await ddb.UntilActive(
            table,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60)),
            status => $"table never became ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("queue-1")));
        // A long string element: size() of a list counts elements, never the bytes inside them.
        AttributeValue[] seed = [S(new string('x', 40)), N("7")];
        await ddb.PutItemAsync(table, Item(("id", S("queue-1")), ("slots", L(seed))));

        var values = Item((":more", L(S("late"))), (":cap", N("3")));
        var grown = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET slots = list_append(slots, :more)",
            ConditionExpression = "size(slots) < :cap",
            ExpressionAttributeValues = values,
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        List<AttributeValue> expected = [.. seed, S("late")];
        Ensure(
            Py.Equal(grown, Item(("slots", L([.. expected])))),
            $"append under size(slots) < 3 with two elements returned {Py.Repr(grown)}, expected {Py.Repr(expected)}");

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET slots = list_append(slots, :more)",
                ConditionExpression = "size(slots) < :cap",
                ExpressionAttributeValues = values,
            }),
            answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ConditionFailed),
            $"append with three elements under size(slots) < 3 answered {Py.Repr((code, message))}");

        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(stored["slots"], L([.. expected])),
            $"after the refused append the list is {Py.Repr(stored["slots"])}, expected {Py.Repr(expected)}");

        // The exact element count also satisfies an equality, which here gates a REMOVE.
        var trimmed = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "REMOVE slots[0]",
            ConditionExpression = "size(slots) = :cap",
            ExpressionAttributeValues = Item((":cap", N("3"))),
            ReturnValues = ReturnValue.ALL_NEW,
        })).Attributes;
        var rest = expected[1..];
        Ensure(
            Py.Equal(trimmed["slots"], L([.. rest])),
            $"REMOVE slots[0] under size(slots) = 3 left {Py.Repr(trimmed["slots"])}, " +
            $"expected {Py.Repr(rest)}");

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(final, Item(("id", S("queue-1")), ("slots", L([.. rest])))),
            $"the stored item after the trim is {Py.Repr(final)}");
    }
}
