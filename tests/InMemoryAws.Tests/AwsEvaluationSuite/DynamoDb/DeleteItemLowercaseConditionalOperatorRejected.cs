// Translated from behavioral/dynamodb/check_delete_item_lowercase_conditional_operator_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-item-lowercase-conditional-operator-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteItemLowercaseConditionalOperatorRejected
{
    private const string Check = "delete-item-lowercase-conditional-operator-rejected";

    /// <summary>
    /// DeleteItem refuses a ConditionalOperator spelled in lowercase, since the enum is
    /// case-sensitive, and leaves the item in place; the same delete under 'OR' removes it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-item-lowercase-conditional-operator-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-condop-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("order-7")));
        await ddb.PutItemAsync(table, Item(("id", S("order-7")), ("colour", S("teal")), ("size", N("4"))));

        // One condition holds (colour) and one does not (size), so only OR lets the delete through.
        Dictionary<string, ExpectedAttributeValue> Expected() => new(StringComparer.Ordinal)
        {
            ["colour"] = new ExpectedAttributeValue { ComparisonOperator = ComparisonOperator.EQ, AttributeValueList = [S("teal")] },
            ["size"] = new ExpectedAttributeValue { ComparisonOperator = ComparisonOperator.EQ, AttributeValueList = [N("9")] },
        };

        DeleteItemRequest Delete(ConditionalOperator op) => new() { TableName = table, Key = key, Expected = Expected(), ConditionalOperator = op };

        // The .NET SDK sends a ConditionalOperator constant in its canonical spelling ("and" goes
        // as "AND"), so the refused value goes as a raw request, as boto3 sends it.
        var body = JsonSerializer.Serialize(new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["TableName"] = table,
            ["Key"] = new { id = new { S = "order-7" } },
            ["Expected"] = new
            {
                colour = new { ComparisonOperator = "EQ", AttributeValueList = new[] { new { S = "teal" } } },
                size = new { ComparisonOperator = "EQ", AttributeValueList = new[] { new { N = "9" } } },
            },
            ["ConditionalOperator"] = "and",
        });
        var response = await ctx.DynamoDbRaw("DeleteItem", body);
        Ensure(response.StatusCode != HttpStatusCode.OK, $"DeleteItem was expected to be refused but returned {response.Body}");
        var got = (response.ErrorCode, response.ErrorMessage);
        Ensure(
            got == (
                "ValidationException",
                "1 validation error detected: Value 'and' at 'conditionalOperator' failed to satisfy " +
                "constraint: Member must satisfy enum value set: [AND, OR]"),
            $"lowercase ConditionalOperator answered {Py.Repr(got)}");

        var survivor = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(survivor, Item(("id", S("order-7")), ("colour", S("teal")), ("size", N("4")))),
            $"the refused delete changed the item; it now reads {Py.Repr(survivor)}");

        var underAnd = (await Refusal(
            () => ddb.DeleteItemAsync(Delete(ConditionalOperator.AND)),
            answer => $"DeleteItem was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(underAnd == ConditionFailed, $"AND over one true and one false condition answered {Py.Repr(underAnd)}");

        var orDelete = Delete(ConditionalOperator.OR);
        orDelete.ReturnValues = ReturnValue.ALL_OLD;
        var removed = await ddb.DeleteItemAsync(orDelete);
        Ensure(
            Py.Equal(removed.Attributes?.GetValueOrDefault("colour"), S("teal")),
            $"the OR delete returned old attributes {Py.Repr(removed.Attributes)}");
        var gone = await ddb.ConsistentItem(table, key);
        Ensure(gone is null, $"after the OR delete the item still reads {Py.Repr(gone)}");
    }
}
