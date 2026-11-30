// Translated from behavioral/dynamodb/check_update_item_delete_set_operand_onto_number_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-delete-set-operand-onto-number-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemDeleteSetOperandOntoNumberAttributeRejected
{
    private const string Check = "update-item-delete-set-operand-onto-number-attribute-rejected";

    /// <summary>
    /// DELETE of a Number Set operand from an attribute stored as a Number is refused and leaves
    /// the item unchanged, while the same operand deleted from a Number Set attribute subtracts it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-delete-set-operand-onto-number-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-numdel-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: Math.Max(5, (int)(ctx.TimeLeftSeconds / 4)));

        var key = Item(("id", S("row-1")));
        await ddb.PutItemAsync(table, Item(("id", S("row-1")), ("score", N("5")), ("picks", NS("5", "7"))));
        var operand = Item((":drop", NS("5")));

        async Task<(string? Code, string? Message)> Refused(Func<Task<UpdateItemResponse>> call)
        {
            var (code, message) = (await Refusal(
                call,
                answer => $"the update was expected to be refused but it returned {answer}")).CodeAndMessage();
            return (code, message ?? "");
        }

        var got = await Refused(() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE score :drop",
            ExpressionAttributeValues = operand,
        }));
        Ensure(
            Py.Equal(got, ("ValidationException", IncorrectOperandType)),
            $"DELETE score :drop with score stored as N answered {Py.Repr(got)}, expected " +
            $"('ValidationException', {Py.Repr(IncorrectOperandType)})");

        got = await Refused(() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE #s :drop",
            ExpressionAttributeNames = Names(("#s", "score")),
            ExpressionAttributeValues = operand,
        }));
        Ensure(
            Py.Equal(got, ("ValidationException", IncorrectOperandType)),
            $"DELETE #s :drop through a name placeholder for the N attribute answered " +
            $"{Py.Repr(got)}, expected ('ValidationException', {Py.Repr(IncorrectOperandType)})");

        var afterRefusal = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(afterRefusal["score"], N("5")),
            $"the refused DELETE changed score to {Py.Repr(afterRefusal["score"])}, expected N 5");
        Ensure(
            Py.Equal(Sorted(afterRefusal["picks"].NS), new[] { "5", "7" }),
            $"the refused DELETE changed picks to {Py.Repr(afterRefusal["picks"])}, expected NS {{5, 7}}");
        var names = Sorted(afterRefusal.Keys);
        Ensure(
            Py.Equal(names, new[] { "id", "picks", "score" }),
            $"the item's attributes after the refusal are {Py.Repr(names)}");

        // The legal neighbour: the identical placeholder form and operand against the Number Set.
        var applied = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE #p :drop",
            ExpressionAttributeNames = Names(("#p", "picks")),
            ExpressionAttributeValues = operand,
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(applied, Item(("picks", NS("7")))),
            $"DELETE #p :drop with #p naming an NS attribute returned {Py.Repr(applied)}, expected NS [7]");

        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, Item(("id", S("row-1")), ("score", N("5")), ("picks", NS("7")))),
            $"the item after the accepted DELETE is {Py.Repr(final)}, expected score 5 and picks [7]");
    }
}
