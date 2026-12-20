// Translated from behavioral/dynamodb/check_update_item_condition_contains_on_literal_map_operand_fails_the_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-on-literal-map-operand-fails-the-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsOnLiteralMapOperandFailsTheWrite
{
    private const string Check = "update-item-condition-contains-on-literal-map-operand-fails-the-write";

    /// <summary>
    /// contains() whose first operand is a Map value is false, not a validation error: key, value
    /// and whole-map operands fail the write, NOT contains holds, and a List value wrapping the map
    /// matches.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-on-literal-map-operand-fails-the-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-litmap-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("sku", S("lamp-04")));
        var original = Item(("sku", S("lamp-04")), ("step_label", S("initial")));
        await ddb.PutItemAsync(table, original);
        var shade = M(("colour", S("ochre")));

        Task<UpdateItemResponse> Stamp(string condition, Dictionary<string, AttributeValue> operands, string step)
        {
            var values = new Dictionary<string, AttributeValue>(operands) { [":step"] = S(step) };
            return ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET step_label = :step",
                ConditionExpression = condition,
                ExpressionAttributeValues = values,
                ReturnValues = ReturnValue.ALL_NEW,
                ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            });
        }

        Task<Dictionary<string, AttributeValue>?> Stored() => ddb.ConsistentItem(table, key);

        foreach (var (what, probe) in new[] { ("its key", S("colour")), ("its value", S("ochre")), ("an equal map", M(("colour", S("ochre")))) })
        {
            var refusal = await Refusal(
                () => Stamp("contains(:doc, :probe)", Item((":doc", shade), (":probe", probe)), "matched"),
                answer => $"the guarded update was applied, answer {answer}");
            var codeMessage = refusal.CodeAndMessage();
            Ensure(
                Py.Equal(codeMessage, ConditionFailed),
                $"contains on a Map value probed with {what} answered {Py.Repr(codeMessage)}, expected {Py.Repr(ConditionFailed)}");
            Ensure(Py.Equal(refusal.OldItem(), original), $"the refusal for {what} handed back {Py.Repr(refusal.OldItem())}, expected {Py.Repr(original)}");
            var now = await Stored();
            Ensure(Py.Equal(now, original), $"after the refusal for {what} the item read back as {Py.Repr(now)}");
        }

        var negated = await Stamp("NOT contains(:doc, :probe)", Item((":doc", shade), (":probe", S("ochre"))), "negated");
        Ensure(
            Py.Equal(negated.Attributes, Item(("sku", S("lamp-04")), ("step_label", S("negated")))),
            $"NOT contains on a Map value returned {Py.Repr(negated.Attributes)}, expected step_label 'negated'");

        var wrapped = await Stamp("contains(:doc, :probe)", Item((":doc", L(shade)), (":probe", shade)), "listed");
        Ensure(
            Py.Equal(wrapped.Attributes, Item(("sku", S("lamp-04")), ("step_label", S("listed")))),
            $"contains on a List value holding the map returned {Py.Repr(wrapped.Attributes)}");

        var final = await Stored();
        Ensure(
            Py.Equal(final, Item(("sku", S("lamp-04")), ("step_label", S("listed")))),
            $"the item finally read back as {Py.Repr(final)}");
    }
}
