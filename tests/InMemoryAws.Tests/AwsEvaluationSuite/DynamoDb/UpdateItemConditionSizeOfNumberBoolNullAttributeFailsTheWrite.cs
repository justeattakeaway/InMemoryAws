// Translated from behavioral/dynamodb/check_update_item_condition_size_of_number_bool_null_attribute_fails_the_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-size-of-number-bool-null-attribute-fails-the-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionSizeOfNumberBoolNullAttributeFailsTheWrite
{
    private const string Check = "update-item-condition-size-of-number-bool-null-attribute-fails-the-write";

    /// <summary>
    /// size() of a Number, a Boolean or a NULL attribute makes an UpdateItem condition false even
    /// against &gt;= 0, refusing the write unchanged; size() of a String and of a List lets it apply.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-size-of-number-bool-null-attribute-fails-the-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-sizetype-");
        await ddb.CreateKeyedTable(table, "ref", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("ref", S("parcel-17")));
        var stored = Spread(
            key,
            ("weight", N("7")),
            ("fragile", Bool(true)),
            ("note", Null()),
            ("code", S("ab-9")),
            ("legs", L(S("depot"), S("van"))),
            ("edits", N("0")));
        await ddb.PutItemAsync(table, stored);

        Task<UpdateItemResponse> Guarded(string attr) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #e = #e + :one",
            ConditionExpression = "size(#a) >= :zero",
            ExpressionAttributeNames = Names(("#e", "edits"), ("#a", attr)),
            ExpressionAttributeValues = Item((":one", N("1")), (":zero", N("0"))),
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        foreach (var attr in new[] { "weight", "fragile", "note" })
        {
            var refusal = await Refusal(() => Guarded(attr), answer => $"the conditional update was applied: {answer}");
            Ensure(
                refusal.CodeAndMessage() == ConditionFailed,
                $"size({attr}) >= 0 over a {Py.Boto(stored[attr]).Keys.First()} attribute answered " +
                $"{Py.Repr(refusal.CodeAndMessage())}, expected {Py.Repr(ConditionFailed)}");
            var old = refusal.OldItem();
            Ensure(Py.Equal(old, stored), $"the refusal for size({attr}) returned the item as {Py.Repr(old)}");
        }

        var unchanged = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(unchanged, stored), $"three refused updates left the item as {Py.Repr(unchanged)}");

        var first = await Guarded("code");
        Ensure(
            Py.Equal(first.Attributes, Item(("edits", N("1")))),
            $"size(code) >= 0 over a String returned {Py.Repr(first.Attributes)}, expected edits 1");
        var second = await Guarded("legs");
        Ensure(
            Py.Equal(second.Attributes, Item(("edits", N("2")))),
            $"size(legs) >= 0 over a List returned {Py.Repr(second.Attributes)}, expected edits 2");

        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, Spread(stored, ("edits", N("2")))),
            $"after two applied and three refused updates the item reads {Py.Repr(final)}");
    }
}
