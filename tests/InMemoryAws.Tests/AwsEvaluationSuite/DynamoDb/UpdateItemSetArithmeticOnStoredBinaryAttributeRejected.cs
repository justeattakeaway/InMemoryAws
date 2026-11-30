// Translated from behavioral/dynamodb/check_update_item_set_arithmetic_on_stored_binary_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-set-arithmetic-on-stored-binary-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemSetArithmeticOnStoredBinaryAttributeRejected
{
    private const string Check = "update-item-set-arithmetic-on-stored-binary-attribute-rejected";

    private static readonly (string, string) TypeRefusal = ("ValidationException", IncorrectOperandType);

    /// <summary>
    /// SET path = path + :n and path - :n are refused when the stored attribute is Binary, while
    /// the same arithmetic on a stored Number applies; the refused update leaves the item as it was.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-set-arithmetic-on-stored-binary-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-binarith-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("row-1")));
        await ddb.PutItemAsync(table, Item(("id", S("row-1")), ("payload", B([0x0a, 0x0b, 0x0c])), ("tally", N("40"))));
        var step = Item((":step", N("2")));

        Task<UpdateItemResponse> Update(string expression) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = expression,
            ExpressionAttributeValues = step,
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var grown = await Update("SET tally = tally + :step");
        Ensure(
            Py.Equal(grown.Attributes, Item(("tally", N("42")))),
            $"SET tally = tally + 2 on Number 40 returned {Py.Repr(grown.Attributes)}, expected 42");
        var shrunk = await Update("SET tally = tally - :step");
        Ensure(
            Py.Equal(shrunk.Attributes, Item(("tally", N("40")))),
            $"SET tally = tally - 2 on Number 42 returned {Py.Repr(shrunk.Attributes)}, expected 40");

        var expected = Item(("id", S("row-1")), ("payload", B([0x0a, 0x0b, 0x0c])), ("tally", N("40")));
        foreach (var expression in new[] { "SET payload = payload + :step", "SET payload = payload - :step" })
        {
            var got = (await Refusal(
                () => Update(expression),
                answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal(got, TypeRefusal),
                $"{Py.Repr(expression)} on a Binary attribute gave {Py.Repr(got)}, expected {Py.Repr(TypeRefusal)}");
            var item = (await ddb.ConsistentItem(table, key))!;
            Ensure(
                Py.Equal(item, expected),
                $"after the refused {Py.Repr(expression)} the item read back as {Py.Repr(item)}, expected {Py.Repr(expected)}");
        }

        var retarget = await Update("SET payload = tally + :step");
        Ensure(
            Py.Equal(retarget.Attributes, Item(("payload", N("42")))),
            $"assigning Number arithmetic over the Binary attribute returned {Py.Repr(retarget.Attributes)}");
        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(final.GetValueOrDefault("payload"), N("42")),
            $"payload read back as {Py.Repr(final.GetValueOrDefault("payload"))} after SET payload = tally + 2");
    }
}
