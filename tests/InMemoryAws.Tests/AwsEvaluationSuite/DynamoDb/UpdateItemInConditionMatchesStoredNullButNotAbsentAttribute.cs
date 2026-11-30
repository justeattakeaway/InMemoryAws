// Translated from behavioral/dynamodb/check_update_item_in_condition_matches_stored_null_but_not_absent_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-in-condition-matches-stored-null-but-not-absent-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemInConditionMatchesStoredNullButNotAbsentAttribute
{
    private const string Check = "update-item-in-condition-matches-stored-null-but-not-absent-attribute";

    /// <summary>
    /// IN holds for an attribute stored as NULL when the list carries a NULL value, and is false
    /// against a list without one and for an absent attribute, so those updates are refused.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-in-condition-matches-stored-null-but-not-absent-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-in-null-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("slot")));
        await ddb.PutItemAsync(table, Item(("pk", S("slot")), ("owner", Null()), ("tick", N("0"))));

        Task<UpdateItemResponse> Bump(string condition, string subject, params (string Name, AttributeValue Value)[] values)
        {
            var attributeValues = Item((":one", N("1")));
            foreach (var (name, value) in values)
            {
                attributeValues[name] = value;
            }

            return ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET #tick = #tick + :one",
                ConditionExpression = condition,
                ExpressionAttributeNames = Names(("#tick", "tick"), ("#subject", subject)),
                ExpressionAttributeValues = attributeValues,
            });
        }

        await Bump("#subject IN (:name, :nothing)", "owner", (":name", S("someone")), (":nothing", Null()));

        var got = (await Refusal(
            () => Bump("#subject IN (:name, :no)", "owner", (":name", S("someone")), (":no", Bool(false))),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"NULL IN (S, BOOL false) must fail the condition, got {Py.Repr(got)}");

        got = (await Refusal(
            () => Bump("#subject IN (:name, :nothing)", "vacant", (":name", S("someone")), (":nothing", Null())),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"an absent attribute must not match a NULL in the IN list, got {Py.Repr(got)}");

        var item = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(item, Item(("pk", S("slot")), ("owner", Null()), ("tick", N("1")))),
            $"only the NULL-matching update may apply (tick 1, owner still NULL), item is {Py.Repr(item)}");
    }
}
