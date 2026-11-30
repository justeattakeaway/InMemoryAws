// Translated from behavioral/dynamodb/check_condition_contains_list_matches_element_by_type_and_number_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.condition-contains-list-matches-element-by-type-and-number-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConditionContainsListMatchesElementByTypeAndNumberValue
{
    private const string Check = "condition-contains-list-matches-element-by-type-and-number-value";

    /// <summary>
    /// contains() on a List attribute matches an element only of the operand's own type, compares
    /// Numbers by value rather than by spelling, and matches a nested List and a Boolean element.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.condition-contains-list-matches-element-by-type-and-number-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-contains-typed-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(() => DropTableAndPoll(ddb, ctx, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, (ctx.TimeLeftSeconds is var left and > 0 ? left : 300.0) - 60.0),
            status => $"table never became ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("bag-1")));
        AttributeValue Elements() => L(N("5"), S("7"), Bool(true), L(S("x")));
        await ddb.PutItemAsync(table, Item(("id", S("bag-1")), ("vals", Elements()), ("hits", N("0"))));

        // ADD 1 to hits only when contains(vals, :v) holds.
        Task<UpdateItemResponse> Bump(AttributeValue operand) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD hits :one",
            ConditionExpression = "contains(vals, :v)",
            ExpressionAttributeValues = Item((":v", operand), (":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        // The element 5 is a Number and 7 is a String: the other type never matches.
        foreach (var operand in new[] { S("5"), N("7") })
        {
            var got = (await Refusal(() => Bump(operand), answer => $"the conditional update was expected to fail but succeeded: {answer}")).CodeAndMessage();
            Ensure(
                got == ConditionFailed,
                $"contains(vals, {Py.Repr(operand)}) over {Py.Repr(Elements())} answered {Py.Repr(got)}, expected {Py.Repr(ConditionFailed)}");
        }

        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(item["hits"], N("0")) && Py.Equal(item["vals"], Elements()),
            $"failed contains() conditions changed the item: {Py.Repr(item)}");

        // Each holding operand applies the update exactly once.
        var holding = new[] { N("5"), N("5.00"), S("7"), Bool(true), L(S("x")) };
        for (var n = 1; n <= holding.Length; n++)
        {
            var operand = holding[n - 1];
            var resp = await Bump(operand);
            Ensure(
                Py.Equal(resp.Attributes, Item(("hits", N(n.ToString(System.Globalization.CultureInfo.InvariantCulture))))),
                $"contains(vals, {Py.Repr(operand)}) over {Py.Repr(Elements())} returned {Py.Repr(resp.Attributes)}, expected hits {n}");
        }

        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, Item(("id", S("bag-1")), ("vals", Elements()), ("hits", N(holding.Length.ToString(System.Globalization.CultureInfo.InvariantCulture))))),
            $"after {holding.Length} holding conditions the item reads {Py.Repr(final)}");
    }

    /// <summary>Delete the table and poll until DescribeTable no longer finds it.</summary>
    private static async Task DropTableAndPoll(IAmazonDynamoDB ddb, FidelityContext ctx, string name)
    {
        try
        {
            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Math.Max(30.0, Math.Min(120.0, ctx.TimeLeftSeconds is var left and > 0 ? left : 120.0)));
        while (FidelityTime.UtcNow < deadline)
        {
            try
            {
                await ddb.DescribeTableAsync(name);
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail("table still present after its delete; deadline passed");
    }
}
