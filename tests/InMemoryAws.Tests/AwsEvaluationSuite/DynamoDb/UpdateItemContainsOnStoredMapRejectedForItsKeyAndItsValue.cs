// Translated from behavioral/dynamodb/check_update_item_contains_on_stored_map_rejected_for_its_key_and_its_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-contains-on-stored-map-rejected-for-its-key-and-its-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemContainsOnStoredMapRejectedForItsKeyAndItsValue
{
    private const string Check = "update-item-contains-on-stored-map-rejected-for-its-key-and-its-value";

    /// <summary>
    /// contains() is not defined on a Map: neither one of its keys nor one of its String values
    /// satisfies an UpdateItem condition on the Map path, while a substring of that value on its path does.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-contains-on-stored-map-rejected-for-its-key-and-its-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ctmap-");
        await ddb.CreateKeyedTable(table, "part", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("part", S("valve-22")));
        var finish = M(("colour", S("teal")), ("coat", S("matte")));
        await ddb.PutItemAsync(table, Item(("part", S("valve-22")), ("finish", finish), ("checks", N("0"))));

        Task<UpdateItemResponse> Tick(string path, string operand)
        {
            var names = Names(("#f", "finish"));
            if (path.Contains("#c", StringComparison.Ordinal))
            {
                names["#c"] = "colour";
            }

            return ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "ADD checks :one",
                ConditionExpression = $"contains({path}, :v)",
                ExpressionAttributeNames = names,
                ExpressionAttributeValues = Item((":one", N("1")), (":v", S(operand))),
                ReturnValues = ReturnValue.UPDATED_NEW,
            });
        }

        var inner = await Tick("#f.#c", "ea");
        Ensure(
            Py.Equal(inner.Attributes, Item(("checks", N("1")))),
            $"a substring of the Map's String value did not apply: {Py.Repr(inner.Attributes)}");

        static string Accepted(string got) => $"the update went through although it should fail: {got}";
        var byKey = await RefusedWith(() => Tick("#f", "colour"), Accepted);
        Ensure(Py.Equal(byKey, ConditionFailed), $"contains of a Map key on the Map path answered {Py.Repr(byKey)}");
        var byValue = await RefusedWith(() => Tick("#f", "teal"), Accepted);
        Ensure(Py.Equal(byValue, ConditionFailed), $"contains of a Map value on the Map path answered {Py.Repr(byValue)}");

        var stored = await ddb.ConsistentItem(table, key);
        var expected = Item(("part", S("valve-22")), ("finish", finish), ("checks", N("1")));
        Ensure(Py.Equal(stored, expected), $"the item reads {Py.Repr(stored)}, expected {Py.Repr(expected)}");
    }
}
