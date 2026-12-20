// Translated from behavioral/dynamodb/check_update_item_contains_on_stored_number_rejected_while_string_twin_applies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-contains-on-stored-number-rejected-while-string-twin-applies</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemContainsOnStoredNumberRejectedWhileStringTwinApplies
{
    private const string Check = "update-item-contains-on-stored-number-rejected-while-string-twin-applies";

    /// <summary>
    /// contains() on a Number attribute is false for its own digits, as a String or a Number
    /// operand, so UpdateItem fails its condition; the same digits on a String twin apply the update.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-contains-on-stored-number-rejected-while-string-twin-applies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ctnum-");
        await ddb.CreateKeyedTable(table, "badge", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("badge", S("guest-3")));
        var seeded = Item(("badge", S("guest-3")), ("pin_num", N("27183")), ("pin_text", S("27183")), ("door", S("shut")));
        await ddb.PutItemAsync(table, seeded);

        Task<UpdateItemResponse> OpenWith(string attr, AttributeValue operand, string door) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET door = :d",
            ConditionExpression = "contains(#p, :sub)",
            ExpressionAttributeNames = Names(("#p", attr)),
            ExpressionAttributeValues = Item((":sub", operand), (":d", S(door))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var twin = await OpenWith("pin_text", S("718"), "ajar");
        Ensure(
            Py.Equal(twin.Attributes, Item(("door", S("ajar")))),
            $"contains of a substring on the String twin did not apply: {Py.Repr(twin.Attributes)}");

        static string Accepted(string resp) => $"the update was applied but should have been refused: {resp}";
        var asText = await RefusedWith(() => OpenWith("pin_num", S("718"), "open"), Accepted);
        Ensure(Py.Equal(asText, ConditionFailed), $"contains of String digits on the Number attribute answered {Py.Repr(asText)}");
        var asNumber = await RefusedWith(() => OpenWith("pin_num", N("27183"), "open"), Accepted);
        Ensure(Py.Equal(asNumber, ConditionFailed), $"contains of the Number's own value on the Number attribute answered {Py.Repr(asNumber)}");

        var stored = await ddb.ConsistentItem(table, key);
        var expected = new Dictionary<string, AttributeValue>(seeded) { ["door"] = S("ajar") };
        Ensure(Py.Equal(stored, expected), $"the item reads {Py.Repr(stored)}, expected {Py.Repr(expected)}");
    }
}
