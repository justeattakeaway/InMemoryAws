// Translated from behavioral/dynamodb/check_delete_item_expected_unknown_comparison_operator_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-item-expected-unknown-comparison-operator-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteItemExpectedUnknownComparisonOperatorRejected
{
    private const string Check = "delete-item-expected-unknown-comparison-operator-rejected";
    private const double TableGoneWaitS = 120.0;

    /// <summary>
    /// DeleteItem whose legacy Expected condition names an operator outside the ComparisonOperator
    /// enum is refused before evaluation and the item survives; the same condition with EQ deletes it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_ExpectedAttributeValue.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-item-expected-unknown-comparison-operator-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-expop-");
        await ddb.CreateKeyedTable(table, "orderId", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: (int)(TableGoneWaitS / 2)));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("orderId", S("order-17")));
        await ddb.PutItemAsync(table, Item(("orderId", S("order-17")), ("phase", S("packed")), ("qty", N("3"))));

        Dictionary<string, ExpectedAttributeValue> Expected(ComparisonOperator op) => new(StringComparer.Ordinal)
        {
            ["phase"] = new ExpectedAttributeValue { ComparisonOperator = op, AttributeValueList = [S("packed")] },
        };

        var (code, message) = (await Refusal(
            () => ddb.DeleteItemAsync(new DeleteItemRequest { TableName = table, Key = key, Expected = Expected(new ComparisonOperator("EQUALS")) }),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        var expectedMessage =
            "1 validation error detected: Value 'EQUALS' at 'expected.phase.member.comparisonOperator' " +
            "failed to satisfy constraint: Member must satisfy enum value set: " +
            "[IN, NULL, BETWEEN, LT, NOT_CONTAINS, EQ, GT, NOT_NULL, NE, LE, BEGINS_WITH, GE, CONTAINS]";
        Ensure(
            (code, message) == ("ValidationException", expectedMessage),
            $"an unknown ComparisonOperator gave {Py.Repr((code, message))}, expected " +
            $"{Py.Repr(("ValidationException", expectedMessage))}");

        var survivor = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(survivor, Item(("orderId", S("order-17")), ("phase", S("packed")), ("qty", N("3")))),
            $"the refused delete changed the item; a consistent read now returns {Py.Repr(survivor)}");

        var deleted = await ddb.DeleteItemAsync(new DeleteItemRequest
        {
            TableName = table,
            Key = key,
            Expected = Expected(ComparisonOperator.EQ),
            ReturnValues = ReturnValue.ALL_OLD,
        });
        Ensure(
            Py.Equal(deleted.Attributes, survivor),
            $"the EQ-conditioned delete returned old attributes {Py.Repr(deleted.Attributes)}, expected {Py.Repr(survivor)}");

        var after = await ddb.ConsistentItem(table, key);
        Ensure(after is null, $"the item is still readable after the EQ delete: {Py.Repr(after)}");
    }
}
