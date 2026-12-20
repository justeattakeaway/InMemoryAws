// Translated from behavioral/dynamodb/check_update_item_condition_begins_with_prefix_path_to_string_set_fails_the_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-begins-with-prefix-path-to-string-set-fails-the-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionBeginsWithPrefixPathToStringSetFailsTheWrite
{
    private const string Check = "update-item-condition-begins-with-prefix-path-to-string-set-fails-the-write";

    /// <summary>
    /// A begins_with prefix operand that is a path to a stored String Set is evaluated, not parsed:
    /// the condition is false and the write fails it, while a path to a matching String applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-begins-with-prefix-path-to-string-set-fails-the-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwsetpath-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("host-11")));
        var seeded = Item(("id", S("host-11")), ("hostname", S("alpha.internal")), ("starts", SS("al", "be")), ("lead", S("al")), ("hits", N("0")));
        await ddb.PutItemAsync(table, seeded);

        Task<UpdateItemResponse> HitIf(string prefixAttr) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #h = #h + :one",
            ConditionExpression = "begins_with(#host, #pre)",
            ExpressionAttributeNames = Names(("#h", "hits"), ("#host", "hostname"), ("#pre", prefixAttr)),
            ExpressionAttributeValues = Item((":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var got = await RefusedWith(() => HitIf("starts"), answer => $"the call was expected to be refused but returned {answer}");
        Ensure(Py.Equal(got, ConditionFailed), $"begins_with(hostname, <String Set path>) answered {Py.Repr(got)}");
        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(stored["hits"], N("0")), $"the failed update moved hits to {Py.Repr(stored["hits"])}");

        var applied = await HitIf("lead");
        Ensure(
            Py.Equal(applied.Attributes, Item(("hits", N("1")))),
            $"begins_with(hostname, <String path 'al'>) returned {Py.Repr(applied.Attributes)}");
        stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Sorted(stored["starts"].SS), new[] { "al", "be" }) && Py.Equal(stored["hits"], N("1")),
            $"after one failed and one applied update the item reads {Py.Repr(stored)}");
    }
}
