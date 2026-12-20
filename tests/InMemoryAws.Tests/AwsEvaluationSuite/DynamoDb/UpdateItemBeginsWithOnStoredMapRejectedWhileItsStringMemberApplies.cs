// Translated from behavioral/dynamodb/check_update_item_begins_with_on_stored_map_rejected_while_its_string_member_applies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-begins-with-on-stored-map-rejected-while-its-string-member-applies</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBeginsWithOnStoredMapRejectedWhileItsStringMemberApplies
{
    private const string Check = "update-item-begins-with-on-stored-map-rejected-while-its-string-member-applies";

    /// <summary>
    /// begins_with on a path holding a Map is false, so UpdateItem fails its condition and NOT of
    /// it holds, while the same String prefix on the Map's String member applies the update.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-begins-with-on-stored-map-rejected-while-its-string-member-applies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwmap-");
        await ddb.CreateKeyedTable(table, "shelf", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("shelf", S("aisle-4")));
        var spec = M(("title", S("lantern-brass")), ("weight", N("3")));
        await ddb.PutItemAsync(table, Item(("shelf", S("aisle-4")), ("spec", spec), ("seen", N("0"))));

        Task<UpdateItemResponse> Bump(string condition, Dictionary<string, string> names) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET seen = seen + :one",
            ConditionExpression = condition,
            ExpressionAttributeNames = names,
            ExpressionAttributeValues = Item((":one", N("1")), (":pre", S("lantern"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var member = await Bump("begins_with(#s.#t, :pre)", Names(("#s", "spec"), ("#t", "title")));
        Ensure(
            Py.Equal(member.Attributes, Item(("seen", N("1")))),
            $"the prefix on the Map's String member did not apply: {Py.Repr(member.Attributes)}");

        var got = await RefusedWith(() => Bump("begins_with(#s, :pre)", Names(("#s", "spec"))), answer => $"the call was expected to be refused but returned {answer}");
        Ensure(Py.Equal(got, ConditionFailed), $"begins_with on the Map attribute itself answered {Py.Repr(got)}");

        var negated = await Bump("NOT begins_with(#s, :pre)", Names(("#s", "spec")));
        Ensure(
            Py.Equal(negated.Attributes, Item(("seen", N("2")))),
            $"NOT begins_with on the Map attribute did not apply: {Py.Repr(negated.Attributes)}");

        var stored = await ddb.ConsistentItem(table, key);
        var expected = Item(("shelf", S("aisle-4")), ("spec", spec), ("seen", N("2")));
        Ensure(Py.Equal(stored, expected), $"the item reads {Py.Repr(stored)}, expected {Py.Repr(expected)}");
    }
}
