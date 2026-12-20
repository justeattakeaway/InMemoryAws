// Translated from behavioral/dynamodb/check_update_item_delete_map_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-delete-map-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemDeleteMapValueRejected
{
    private const string Check = "update-item-delete-map-value-rejected";

    /// <summary>
    /// DELETE with a Map value is refused as a wrong operand type, against a stored Number Set and a
    /// stored Map, and leaves the item as it was; a Number Set value removes its numbers from the set.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-delete-map-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-delmap-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("sku", S("widget-7")));
        var seed = Item(("sku", S("widget-7")), ("sizes", NS("4", "8", "15")), ("dims", M(("w", N("3")), ("h", N("9")))));
        await ddb.PutItemAsync(table, seed);
        var asMap = M(("w", N("3")));
        var deleteMap = (
            "ValidationException",
            "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for operator " +
            "or function; operator: DELETE, operand type: MAP, typeSet: ALLOWED_FOR_DELETE_OPERAND");

        Func<Task<UpdateItemResponse>> Delete(string path, AttributeValue value) => () => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = $"DELETE {path} :drop",
            ExpressionAttributeValues = Item((":drop", value)),
            ReturnValues = ReturnValue.ALL_NEW,
        });

        static string Accepted(string result) => $"expected a refusal, the update applied and returned {result}";
        static List<string> ByValue(List<string> numbers) => [.. numbers.OrderBy(n => decimal.Parse(n, System.Globalization.CultureInfo.InvariantCulture))];

        var got = await RefusedWith(Delete("sizes", asMap), Accepted);
        Ensure(Py.Equal(got, deleteMap), $"DELETE of a Map value from a Number Set answered {Py.Repr(got)}");
        got = await RefusedWith(Delete("dims", asMap), Accepted);
        Ensure(Py.Equal(got, deleteMap), $"DELETE of a Map value from a stored Map answered {Py.Repr(got)}");

        var kept = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(kept["dims"], seed["dims"]), $"the refused DELETE changed dims to {Py.Repr(kept["dims"])}");
        Ensure(Py.Equal(ByValue(kept["sizes"].NS), new[] { "4", "8", "15" }), $"the refused DELETE changed sizes to {Py.Repr(kept["sizes"])}");
        Ensure(Py.Equal(Sorted(kept.Keys), Sorted(seed.Keys)), $"the refused DELETE left attributes {Py.Repr(Sorted(kept.Keys))}");

        // The legal neighbour: a Number Set value subtracts its numbers, by numeric value.
        var after = (await Delete("sizes", NS("8.0"))()).Attributes;
        Ensure(Py.Equal(ByValue(after["sizes"].NS), new[] { "4", "15" }), $"DELETE of a Number Set value returned sizes={Py.Repr(after.GetValueOrDefault("sizes"))}");
        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(ByValue(final["sizes"].NS), new[] { "4", "15" }), $"sizes read back {Py.Repr(final["sizes"])}");
        Ensure(Py.Equal(final["dims"], seed["dims"]), $"dims read back {Py.Repr(final["dims"])}");
    }
}
