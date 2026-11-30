// Translated from behavioral/dynamodb/check_update_item_attribute_type_string_set_matches_only_ss.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-type-string-set-matches-only-ss</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeTypeStringSetMatchesOnlySs
{
    private const string Check = "update-item-attribute-type-string-set-matches-only-ss";

    /// <summary>
    /// attribute_type(path, "SS") is true for a String Set, so a conditional ADD grows the set;
    /// "S" (its element type) and "NS" are false on the same attribute and leave the set as it was.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-type-string-set-matches-only-ss")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-atss-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("sku", S("lamp-02")));
        await ddb.PutItemAsync(table, Item(("sku", S("lamp-02")), ("finishes", SS("brass", "matte"))));

        Task<UpdateItemResponse> AddFinish(string typeToken, string finish) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD #f :new",
            ConditionExpression = "attribute_type(#f, :t)",
            ExpressionAttributeNames = Names(("#f", "finishes")),
            ExpressionAttributeValues = Item((":t", S(typeToken)), (":new", SS(finish))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var grown = await AddFinish("SS", "chrome");
        var got = Sorted(grown.Attributes["finishes"].SS);
        Ensure(
            Py.Equal(got, new[] { "brass", "chrome", "matte" }),
            $"attribute_type SS did not let ADD grow the set: {Py.Repr(got)}");

        foreach (var token in new[] { "S", "NS" })
        {
            var refused = (await Refusal(
                () => AddFinish(token, "copper"),
                answer => $"the write should have failed its condition but returned {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal(refused, ConditionFailed),
                $"attribute_type {token} on a String Set gave {Py.Repr(refused)}");
        }

        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Py.Boto(item["finishes"]).Keys.ToList(), new[] { "SS" }),
            $"the attribute changed type: {Py.Repr(item["finishes"])}");
        Ensure(
            Py.Equal(Sorted(item["finishes"].SS), new[] { "brass", "chrome", "matte" }),
            $"a refused ADD changed the set: {Py.Repr(Sorted(item["finishes"].SS))}");
    }
}
