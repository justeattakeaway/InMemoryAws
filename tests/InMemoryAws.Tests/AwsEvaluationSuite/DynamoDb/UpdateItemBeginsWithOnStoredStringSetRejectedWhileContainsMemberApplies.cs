// Translated from behavioral/dynamodb/check_update_item_begins_with_on_stored_string_set_rejected_while_contains_member_applies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-begins-with-on-stored-string-set-rejected-while-contains-member-applies</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBeginsWithOnStoredStringSetRejectedWhileContainsMemberApplies
{
    private const string Check = "update-item-begins-with-on-stored-string-set-rejected-while-contains-member-applies";

    /// <summary>
    /// begins_with on a String Set fails UpdateItem's condition even when every member starts
    /// with the prefix, while contains() of a whole member on the same set applies the update.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-begins-with-on-stored-string-set-rejected-while-contains-member-applies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwss-");
        await ddb.CreateKeyedTable(table, "lot", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("lot", S("kiln-7")));
        await ddb.PutItemAsync(table, Item(("lot", S("kiln-7")), ("finishes", SS("amber-glass", "amber-tile")), ("grade", S("raw"))));

        Task<UpdateItemResponse> Regrade(string condition, string operand, string grade) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET grade = :g",
            ConditionExpression = condition,
            ExpressionAttributeNames = Names(("#f", "finishes")),
            ExpressionAttributeValues = Item((":v", S(operand)), (":g", S(grade))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var held = await Regrade("contains(#f, :v)", "amber-glass", "sorted");
        Ensure(
            Py.Equal(held.Attributes, Item(("grade", S("sorted")))),
            $"contains of a whole String Set member did not apply: {Py.Repr(held.Attributes)}");

        var got = await RefusedWith(() => Regrade("begins_with(#f, :v)", "amber", "glazed"), answer => $"the call was expected to be refused but returned {answer}");
        Ensure(Py.Equal(got, ConditionFailed), $"begins_with on the String Set answered {Py.Repr(got)}");

        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(item["grade"], S("sorted")), $"grade after the failed condition is {Py.Repr(item["grade"])}");
        var finishes = Sorted(item["finishes"].SS);
        Ensure(Py.Equal(finishes, new[] { "amber-glass", "amber-tile" }), $"the String Set now reads {Py.Repr(finishes)}");
    }
}
