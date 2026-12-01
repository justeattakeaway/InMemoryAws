// Translated from behavioral/dynamodb/check_update_add_onto_list_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-add-onto-list-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateAddOntoListAttributeRejected
{
    private const string Check = "update-add-onto-list-attribute-rejected";

    /// <summary>
    /// ADD whose path holds a List is refused and the whole expression, its valid Number clause
    /// included, leaves the item untouched; without the List clause the same ADD applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-add-onto-list-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-addlist-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        var key = Item(("id", S("basket-7")));
        await ddb.PutItemAsync(table, Item(
            ("id", S("basket-7")),
            ("labels", L(S("red"), N("4"))),
            ("visits", N("10"))));

        async Task<Dictionary<string, AttributeValue>> Current() => (await ddb.ConsistentItem(table, key))!;

        var before = await Current();
        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "ADD visits :step, labels :step",
                ExpressionAttributeValues = Item((":step", N("1"))),
            }),
            answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException", IncorrectOperandType)),
            $"ADD onto a List attribute answered {Py.Repr(got)}");
        var afterRefusal = await Current();
        Ensure(
            Py.Equal(afterRefusal, before),
            $"a refused update changed the item from {Py.Repr(before)} to {Py.Repr(afterRefusal)}");

        // The legal neighbour: the same ADD without the List clause, then a list append via SET.
        var ok = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD visits :step SET labels = list_append(labels, :tail)",
            ExpressionAttributeValues = Item((":step", N("1")), (":tail", L(S("blue")))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(Py.Equal(ok.GetValueOrDefault("visits"), N("11")), $"ADD on the Number returned {Py.Repr(ok.GetValueOrDefault("visits"))}");
        var final = await Current();
        Ensure(Py.Equal(final["visits"], N("11")), $"visits read back as {Py.Repr(final["visits"])}, not 11");
        Ensure(
            Py.Equal(final["labels"], L(S("red"), N("4"), S("blue"))),
            $"labels read back as {Py.Repr(final["labels"])}; expected the two originals then 'blue'");
    }
}
