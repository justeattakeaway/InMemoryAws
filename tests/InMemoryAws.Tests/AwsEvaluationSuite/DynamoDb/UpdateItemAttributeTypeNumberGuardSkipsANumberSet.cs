// Translated from behavioral/dynamodb/check_update_item_attribute_type_number_guard_skips_a_number_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-type-number-guard-skips-a-number-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeTypeNumberGuardSkipsANumberSet
{
    private const string Check = "update-item-attribute-type-number-guard-skips-a-number-set";

    /// <summary>
    /// attribute_type with type N holds for a scalar number, so a guarded increment applies, and is
    /// false for a number set of the same name; type NS holds for the set and is false for the scalar.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-type-number-guard-skips-a-number-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-numtype-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table never reached ACTIVE; last status {Py.Repr(status)}");

        var scalarKey = Item(("id", S("stock-scalar")));
        var setKey = Item(("id", S("stock-set")));
        await ddb.PutItemAsync(table, Item(("id", S("stock-scalar")), ("qty", N("-2.5"))));
        await ddb.PutItemAsync(table, Item(("id", S("stock-set")), ("qty", NS("4", "9"))));

        Task<UpdateItemResponse> Bump(Dictionary<string, AttributeValue> key, string typeName) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #q = #q + :d",
            ConditionExpression = "attribute_type(#q, :t)",
            ExpressionAttributeNames = Names(("#q", "qty")),
            ExpressionAttributeValues = Item((":t", S(typeName)), (":d", N("10"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var output = await Bump(scalarKey, "N");
        Ensure(
            Py.Equal(output.Attributes, Item(("qty", N("7.5")))),
            $"an increment guarded by attribute_type N returned {Py.Repr(output.Attributes)}, " +
            "expected qty 7.5");
        await ConditionFailure(() => Bump(setKey, "N"), "attribute_type N on a number set");

        var labelled = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = setKey,
            UpdateExpression = "SET #label = :l",
            ConditionExpression = "attribute_type(#q, :t)",
            ExpressionAttributeNames = Names(("#q", "qty"), ("#label", "label")),
            ExpressionAttributeValues = Item((":t", S("NS")), (":l", S("bin-seven"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(labelled.Attributes, Item(("label", S("bin-seven")))),
            "a label write guarded by attribute_type NS on a number set returned " +
            $"{Py.Repr(labelled.Attributes)}, expected label bin-seven");
        await ConditionFailure(() => Bump(scalarKey, "NS"), "attribute_type NS on a scalar number");

        var scalar = (await ddb.ConsistentItem(table, scalarKey))!;
        Ensure(
            Py.Equal(scalar.GetValueOrDefault("qty"), N("7.5")),
            $"the scalar item reads qty {Py.Repr(scalar.GetValueOrDefault("qty"))}, expected only the one increment (7.5)");
        var storedSet = (await ddb.ConsistentItem(table, setKey))!;
        var qty = storedSet.GetValueOrDefault("qty");
        Ensure(
            qty?.NS is not null && Py.Equal(Sorted(Py.Boto(qty).Keys), new[] { "NS" }) && Py.Equal(Sorted(qty.NS), new[] { "4", "9" }),
            $"the number-set item reads qty {Py.Repr(qty)}, expected the untouched set {{4, 9}}");
        Ensure(
            Py.Equal(storedSet.GetValueOrDefault("label"), S("bin-seven")),
            $"the number-set item reads label {Py.Repr(storedSet.GetValueOrDefault("label"))}, expected bin-seven from the " +
            "write guarded by attribute_type NS");
    }

    /// <summary>Assert <paramref name="fn"/> fails its condition with the exact code and message.</summary>
    private static async Task ConditionFailure(Func<Task<UpdateItemResponse>> fn, string what)
    {
        var got = (await Refusal(fn, answer => $"{what} was applied, but its condition is false: {answer}")).CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"{what} gave {Py.Repr(got)}, expected {Py.Repr(ConditionFailed)}");
    }
}
