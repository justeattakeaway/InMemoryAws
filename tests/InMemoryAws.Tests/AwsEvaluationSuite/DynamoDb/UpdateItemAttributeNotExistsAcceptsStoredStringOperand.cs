// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_accepts_stored_string_operand.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-accepts-stored-string-operand</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsAcceptsStoredStringOperand
{
    private const string Check = "update-item-attribute-not-exists-accepts-stored-string-operand";

    /// <summary>
    /// attribute_not_exists on a path holding a String is accepted by UpdateItem: an empty
    /// string counts as present and blocks the write, and an item without the attribute is written.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-accepts-stored-string-operand")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-anes-");
        await ddb.CreateKeyedTable(table, "handle", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var blank = Item(("handle", S("otter")), ("nickname", S("")), ("level", N("3")));
        var bare = Item(("handle", S("heron")), ("level", N("5")));
        await ddb.PutItemAsync(table, blank);
        await ddb.PutItemAsync(table, bare);

        Task<UpdateItemResponse> SetNickname(string handle) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("handle", S(handle))),
            UpdateExpression = "SET #nick = :nick ADD #lvl :bump",
            ConditionExpression = "attribute_not_exists(#nick)",
            ExpressionAttributeNames = Names(("#nick", "nickname"), ("#lvl", "level")),
            ExpressionAttributeValues = Item((":nick", S("swift")), (":bump", N("1"))),
        });

        var err = await Refusal(() => SetNickname("otter"), answer => $"expected the condition to stop the write, got {answer}");
        var got = err.CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"attribute_not_exists on a stored empty String answered {Py.Repr(got)}");
        var unchanged = await ddb.ConsistentItem(table, Item(("handle", blank["handle"])));
        Ensure(
            Py.Equal(unchanged, blank),
            $"neither attribute may change when the condition fails, the item reads {Py.Repr(unchanged)}");

        // The neighbour: the same expression on an item with no nickname attribute is applied.
        await SetNickname("heron");
        var written = await ddb.ConsistentItem(table, Item(("handle", bare["handle"])));
        var expected = Item(("handle", S("heron")), ("nickname", S("swift")), ("level", N("6")));
        Ensure(Py.Equal(written, expected), $"the accepted update left {Py.Repr(written)}, expected {Py.Repr(expected)}");
    }
}
