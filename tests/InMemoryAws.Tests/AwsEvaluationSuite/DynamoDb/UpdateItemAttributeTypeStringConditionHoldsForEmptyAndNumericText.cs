// Translated from behavioral/dynamodb/check_update_item_attribute_type_string_condition_holds_for_empty_and_numeric_text.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-type-string-condition-holds-for-empty-and-numeric-text</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeTypeStringConditionHoldsForEmptyAndNumericText
{
    private const string Check = "update-item-attribute-type-string-condition-holds-for-empty-and-numeric-text";

    /// <summary>
    /// attribute_type(path, 'S') is true for an empty string and for digit-only text alike, so the
    /// guarded update applies; 'N' and 'SS' are false for that text and the item stays as it was.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-type-string-condition-holds-for-empty-and-numeric-text")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-stype-");
        await ddb.CreateKeyedTable(table, "acct", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("acct", S("ledger-1")));
        await ddb.PutItemAsync(
            table,
            Item(("acct", S("ledger-1")), ("memo", S("")), ("code", S("4096")), ("state", S("open"))));
        var names = Names(("#m", "memo"), ("#c", "code"), ("#st", "state"));

        var ok = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #st = :next",
            ConditionExpression = "attribute_type(#m, :str) AND attribute_type(#c, :str)",
            ExpressionAttributeNames = names,
            ExpressionAttributeValues = Item((":next", S("checked")), (":str", S("S"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(ok.Attributes, Item(("state", S("checked")))),
            "update guarded by attribute_type 'S' on an empty and a digit-only string returned " +
            $"{Py.Repr(ok.Attributes)}, expected state set to 'checked'");

        foreach (var (path, wrong) in new[] { ("#c", "N"), ("#m", "SS") })
        {
            var exc = await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = "SET #st = :next",
                    ConditionExpression = $"attribute_type({path}, :bad)",
                    ExpressionAttributeNames = Names(("#st", names["#st"]), (path, names[path])),
                    ExpressionAttributeValues = Item((":next", S("reopened")), (":bad", S(wrong))),
                }),
                answer => $"the update should have failed its condition but answered {answer}");
            var got = exc.CodeAndMessage();
            Ensure(
                Py.Equal(got, ConditionFailed),
                $"attribute_type({names[path]}, {Py.Repr(wrong)}) on a string attribute answered {Py.Repr(got)}");
        }

        var item = await ddb.ConsistentItem(table, key);
        Ensure(item is not null, "the ledger item is missing");
        Ensure(
            Py.Equal(item.GetValueOrDefault("state"), S("checked")),
            $"state is {Py.Repr(item.GetValueOrDefault("state"))}; the mismatched type conditions must not have applied");
        Ensure(
            Py.Equal(item.GetValueOrDefault("memo"), S("")) && Py.Equal(item.GetValueOrDefault("code"), S("4096")),
            $"memo/code changed to {Py.Repr(item.GetValueOrDefault("memo"))}/{Py.Repr(item.GetValueOrDefault("code"))}");
    }
}
