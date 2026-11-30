// Translated from behavioral/dynamodb/check_update_item_in_condition_on_number_set_rejects_subset_superset_and_string_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-in-condition-on-number-set-rejects-subset-superset-and-string-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemInConditionOnNumberSetRejectsSubsetSupersetAndStringSet
{
    private const string Check = "update-item-in-condition-on-number-set-rejects-subset-superset-and-string-set";

    /// <summary>
    /// IN on a Number Set attribute compares whole set values: the same members in another order
    /// or spellings match, while a subset, a superset or a String Set of the same digits do not.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-in-condition-on-number-set-rejects-subset-superset-and-string-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-in-ns-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("board")));
        await ddb.PutItemAsync(table, Item(("pk", S("board")), ("picks", NS("4", "8", "15")), ("hits", N("0"))));

        Task<UpdateItemResponse> Bump(AttributeValue first, AttributeValue second) =>
            ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET hits = hits + :one",
                ConditionExpression = "picks IN (:first, :second)",
                ExpressionAttributeValues = Item((":one", N("1")), (":first", first), (":second", second)),
            });

        await Bump(NS("4", "8"), NS("15", "4", "8"));
        // Set members compare as numbers, so other spellings of the same values still match.
        await Bump(NS("4", "8"), NS("4.0", "08", "1.5E1"));

        var got = (await Refusal(
            () => Bump(NS("4", "8"), NS("4", "8", "15", "16")),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"a subset and a superset must not match the stored Number Set, got {Py.Repr(got)}");

        got = (await Refusal(
            () => Bump(SS("4", "8", "15"), N("4")),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"a String Set and a Number must not equal a Number Set, got {Py.Repr(got)}");

        var item = await ddb.ConsistentItem(table, key) ?? [];
        Ensure(Py.Equal(item.GetValueOrDefault("hits"), N("2")), $"only the two matching updates may apply (hits 2), item is {Py.Repr(item)}");
        Ensure(
            Py.Equal(Sorted(item.GetValueOrDefault("picks")?.NS), Sorted(["4", "8", "15"])),
            $"the stored Number Set must be untouched, item is {Py.Repr(item)}");
    }
}
