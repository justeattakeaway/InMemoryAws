// Translated from behavioral/dynamodb/check_update_item_attribute_type_non_string_type_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-type-non-string-type-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeTypeNonStringTypeOperandRejected
{
    private const string Check = "update-item-attribute-type-non-string-type-operand-rejected";

    /// <summary>
    /// attribute_type's type operand must be a String naming a type: a Number or a String Set
    /// value there is a ValidationException that writes nothing, while the String 'N' holds and applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-type-non-string-type-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-atyop-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("sku", S("bolt-m6")));
        var stored = Item(("sku", S("bolt-m6")), ("price", N("12.4")));
        await ddb.PutItemAsync(table, stored);

        Task<UpdateItemResponse> Reprice(AttributeValue typeOperand) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #p = :new",
            ConditionExpression = "attribute_type(#p, :t)",
            ExpressionAttributeNames = Names(("#p", "price")),
            ExpressionAttributeValues = Item((":t", typeOperand), (":new", N("13.10"))),
        });

        foreach (var (operand, typeName) in new[] { (N("1"), "N"), (SS("N"), "SS") })
        {
            var got = await RefusedWith(() => Reprice(operand), answer => $"the call should have been refused but was applied: {answer}");
            var want = ("ValidationException", TypeOperandMessage(typeName));
            Ensure(Py.Equal(got, want), $"attribute_type with a {typeName} type operand answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        }

        var unchanged = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(unchanged, stored), $"the refused writes changed the item to {Py.Repr(unchanged)}");

        // The legal neighbour: the type named by a String value.
        await Reprice(S("N"));
        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, Item(("sku", S("bolt-m6")), ("price", N("13.1")))),
            $"the write guarded by attribute_type(price, 'N') left the item as {Py.Repr(final)}");
    }

    private static string TypeOperandMessage(string typeName) =>
        "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for " +
        $"operator or function; operator or function: attribute_type, operand type: {typeName}";
}
