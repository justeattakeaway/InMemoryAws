// Translated from behavioral/dynamodb/check_update_item_condition_begins_with_on_stored_string_set_fails_the_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-begins-with-on-stored-string-set-fails-the-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionBeginsWithOnStoredStringSetFailsTheWrite
{
    private const string Check = "update-item-condition-begins-with-on-stored-string-set-fails-the-write";

    /// <summary>
    /// begins_with whose path is a stored String Set is false even when a member has the prefix,
    /// so the update fails its condition; the same prefix on a String attribute applies the write.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-begins-with-on-stored-string-set-fails-the-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwss-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("crate-7")));
        await ddb.PutItemAsync(table, Item(("id", S("crate-7")), ("labels", SS("red-1", "blue")), ("headline", S("red-1")), ("bumps", N("0"))));

        Task<UpdateItemResponse> BumpIfPrefixed(string attr) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #b = #b + :one",
            ConditionExpression = "begins_with(#a, :pre)",
            ExpressionAttributeNames = Names(("#b", "bumps"), ("#a", attr)),
            ExpressionAttributeValues = Item((":one", N("1")), (":pre", S("red"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        async Task<AttributeValue> StoredBumps() => (await ddb.ConsistentItem(table, key))!["bumps"];

        var got = await RefusedWith(() => BumpIfPrefixed("labels"), answer => $"the conditional update was applied, returning {answer}");
        Ensure(
            Py.Equal(got, ConditionFailed),
            $"begins_with on a String Set holding 'red-1' with prefix 'red' answered {Py.Repr(got)}, " +
            $"expected {Py.Repr(ConditionFailed)}");
        var bumps = await StoredBumps();
        Ensure(Py.Equal(bumps, N("0")), $"the refused update still changed bumps to {Py.Repr(bumps)}");

        var applied = await BumpIfPrefixed("headline");
        Ensure(
            Py.Equal(applied.Attributes, Item(("bumps", N("1")))),
            $"begins_with on the String 'red-1' with prefix 'red' returned {Py.Repr(applied.Attributes)}");
        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Sorted(item["labels"].SS), new[] { "blue", "red-1" }) && Py.Equal(item["bumps"], N("1")),
            $"after one refused and one applied update the item reads {Py.Repr(item)}");
    }
}
