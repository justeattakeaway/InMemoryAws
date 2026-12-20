// Translated from behavioral/dynamodb/check_update_item_condition_begins_with_reads_prefix_from_another_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-begins-with-reads-prefix-from-another-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionBeginsWithReadsPrefixFromAnotherAttribute
{
    private const string Check = "update-item-condition-begins-with-reads-prefix-from-another-attribute";

    /// <summary>
    /// begins_with takes its prefix operand from another attribute of the same item: the write
    /// applies while the stored prefix matches and fails its condition once that attribute changes.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-begins-with-reads-prefix-from-another-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwpath-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("part-42")));
        await ddb.PutItemAsync(table, Item(("id", S("part-42")), ("sku", S("ab-1234")), ("family", S("ab-")), ("rev", N("0"))));

        Task<UpdateItemResponse> Guarded(string update, Dictionary<string, AttributeValue> values) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = update,
            ConditionExpression = "begins_with(#sku, #fam)",
            ExpressionAttributeNames = Names(("#sku", "sku"), ("#fam", "family"), ("#rev", "rev")),
            ExpressionAttributeValues = values,
            ReturnValues = ReturnValue.ALL_NEW,
        });

        // The prefix 'ab-' is read from the item itself, and the same write moves it to 'zz-'.
        var first = (await Guarded("SET #rev = #rev + :one, #fam = :next", Item((":one", N("1")), (":next", S("zz-"))))).Attributes;
        Ensure(
            Py.Equal(first["rev"], N("1")) && Py.Equal(first["family"], S("zz-")),
            $"begins_with(sku, family) with family 'ab-' did not apply the write: {Py.Repr(first)}");

        var got = await RefusedWith(() => Guarded("SET #rev = #rev + :one", Item((":one", N("1")))), answer => $"the call was expected to be refused but returned {answer}");
        Ensure(Py.Equal(got, ConditionFailed), $"begins_with(sku, family) with family 'zz-' answered {Py.Repr(got)}");

        var item = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(item, Item(("id", S("part-42")), ("sku", S("ab-1234")), ("family", S("zz-")), ("rev", N("1")))),
            $"after one applied and one failed update the item reads {Py.Repr(item)}");
    }
}
