// Translated from behavioral/dynamodb/check_update_item_condition_between_map_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-between-map-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionBetweenMapBoundsRejected
{
    private const string Check = "update-item-condition-between-map-bounds-rejected";

    private static readonly (string, string) BetweenOnMap = (
        "ValidationException",
        "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for " +
        "operator or function; operator or function: BETWEEN, operand type: M");

    /// <summary>
    /// An UpdateItem condition `x BETWEEN :lo AND :hi` with a map bound is a ValidationException
    /// and writes nothing, while numeric bounds gate the write and a map-typed stored path just fails it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-between-map-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-between-map-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table {table} still {Py.Repr(status)} when its wait ran out");

        var key = Item(("id", S("gauge-7")));
        var shelf = M(("row", N("4")), ("bay", S("east")));
        await ddb.PutItemAsync(table, Item(("id", S("gauge-7")), ("reading", N("42")), ("shelf", shelf), ("stamp", S("initial"))));

        Task<UpdateItemResponse> StampIf(string condition, AttributeValue lo, AttributeValue hi, string stamp) =>
            ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET stamp = :stamp",
                ConditionExpression = condition,
                ExpressionAttributeValues = Item((":lo", lo), (":hi", hi), (":stamp", S(stamp))),
            });

        async Task<Dictionary<string, AttributeValue>> Stored() => (await ddb.ConsistentItem(table, key))!;

        async Task<(string? Code, string? Message)> Refused(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();

        // The legal neighbour: numeric bounds around the stored number let the write through.
        await StampIf("reading BETWEEN :lo AND :hi", N("10"), N("90"), "in-range");
        var seen = await Stored();
        Ensure(Py.Equal(seen["stamp"], S("in-range")), $"numeric BETWEEN that holds left stamp {Py.Repr(seen["stamp"])}");

        // Numeric bounds that exclude the stored number fail the condition and leave the item alone.
        var got = await Refused(() => StampIf("reading BETWEEN :lo AND :hi", N("50"), N("90"), "out-of-range"));
        Ensure(Py.Equal(got, ConditionFailed), $"numeric BETWEEN excluding 42 answered {Py.Repr(got)}");
        seen = await Stored();
        Ensure(
            Py.Equal(seen["stamp"], S("in-range")),
            $"a numeric BETWEEN that does not hold still wrote stamp {Py.Repr(seen["stamp"])}");

        var loMap = M(("floor", N("10")));
        var hiMap = M(("ceiling", N("90")));
        got = await Refused(() => StampIf("reading BETWEEN :lo AND :hi", loMap, hiMap, "two-maps"));
        Ensure(Py.Equal(got, BetweenOnMap), $"BETWEEN with two map bounds answered {Py.Repr(got)}");

        got = await Refused(() => StampIf("reading BETWEEN :lo AND :hi", N("10"), hiMap, "upper-map"));
        Ensure(Py.Equal(got, BetweenOnMap), $"BETWEEN with a numeric lower and a map upper bound answered {Py.Repr(got)}");

        seen = await Stored();
        Ensure(
            Py.Equal(seen["stamp"], S("in-range")),
            $"a refused BETWEEN with a map bound still wrote stamp {Py.Repr(seen["stamp"])}");

        // A stored map under numeric bounds is no type error: the condition is simply false.
        got = await Refused(() => StampIf("shelf BETWEEN :lo AND :hi", N("0"), N("100"), "map-path"));
        Ensure(Py.Equal(got, ConditionFailed), $"BETWEEN over the stored map path answered {Py.Repr(got)}");

        var final = await Stored();
        Ensure(
            Py.Equal(final, Item(("id", S("gauge-7")), ("reading", N("42")), ("shelf", shelf), ("stamp", S("in-range")))),
            $"item after the refused writes is {Py.Repr(final)}");
    }
}
