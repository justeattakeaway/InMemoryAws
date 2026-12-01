// Translated from behavioral/dynamodb/check_update_item_in_condition_matches_string_set_by_set_equality.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-in-condition-matches-string-set-by-set-equality</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemInConditionMatchesStringSetBySetEquality
{
    private const string Check = "update-item-in-condition-matches-string-set-by-set-equality";

    /// <summary>
    /// IN against a string-set attribute holds when one listed set equals it regardless of order,
    /// so the update applies; a list holding only a subset and a superset fails the condition.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-in-condition-matches-string-set-by-set-equality")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ssin-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: PollAttempts(ctx))());
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: PollAttempts(ctx));

        var key = Item(("pk", S("palette")));
        await ddb.PutItemAsync(table, Item(("pk", S("palette")), ("hues", SS("teal", "amber")), ("n", N("0"))));

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET n = :one",
            ConditionExpression = "hues IN (:a, :b)",
            ExpressionAttributeValues = Item(
                (":one", N("1")),
                (":a", SS("violet")),
                (":b", SS("amber", "teal"))),
        });
        var hit = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(hit["n"], N("1")),
            $"IN listing a set equal to the stored one did not let the update apply: n is {Py.Repr(hit["n"])}");

        var (accepted, error) = await FidelityContext.Capture(() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET n = :two",
            ConditionExpression = "hues IN (:a, :b)",
            ExpressionAttributeValues = Item(
                (":two", N("2")),
                (":a", SS("teal")),
                (":b", SS("amber", "teal", "violet"))),
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
        }));
        if (error is null)
        {
            throw Fail($"IN over a subset and a superset was treated as a match: {Py.Repr(accepted)}");
        }

        var outcome = error.CodeAndMessage();
        var old = error.OldItem();
        Ensure(
            Py.Equal(outcome, ConditionFailed),
            $"IN over a subset and a superset answered {Py.Repr(outcome)}, expected the conditional check to fail");
        Ensure(
            old is not null && Py.Equal(old["n"], N("1")),
            $"the failed condition returned {Py.Repr(old)} as the old item, expected n = 1");
        Ensure(
            Py.Equal(Sorted(old["hues"].SS), Sorted(["teal", "amber"])),
            $"the old item carried hues {Py.Repr(old["hues"])}, expected teal and amber");

        var miss = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(miss["n"], N("1")), $"a failed IN condition still changed n to {Py.Repr(miss["n"])}");
    }

    /// <summary>The check's <c>_poll_settings</c>: 2-second attempts in what the budget leaves less 60 seconds.</summary>
    private static int PollAttempts(FidelityContext ctx) => Math.Max(5, (int)(Math.Max(0.0, ctx.TimeLeftSeconds - 60.0) / 2));
}
