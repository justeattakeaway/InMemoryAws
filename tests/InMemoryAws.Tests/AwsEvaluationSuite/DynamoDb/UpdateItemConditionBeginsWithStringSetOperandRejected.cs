// Translated from behavioral/dynamodb/check_update_item_condition_begins_with_string_set_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-begins-with-string-set-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionBeginsWithStringSetOperandRejected
{
    private const string Check = "update-item-condition-begins-with-string-set-operand-rejected";

    /// <summary>
    /// A begins_with condition whose prefix is a String Set is refused by UpdateItem with
    /// ValidationException and leaves the item unchanged; a plain String prefix is accepted.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-begins-with-string-set-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-bwss-");
        await ddb.CreateKeyedTable(name, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("doc", S("memo-31")));
        await ddb.PutItemAsync(name, Item(("doc", S("memo-31")), ("path", S("archive/2019/q3")), ("state", S("draft"))));

        UpdateItemRequest Update(AttributeValue prefix) => new()
        {
            TableName = name,
            Key = key,
            UpdateExpression = "SET #st = :final",
            ConditionExpression = "begins_with(#p, :prefix)",
            ExpressionAttributeNames = Names(("#st", "state"), ("#p", "path")),
            ExpressionAttributeValues = Item((":final", S("filed")), (":prefix", prefix)),
        };

        var got = (await Refusal(
            () => ddb.UpdateItemAsync(Update(SS("archive/", "inbox/"))),
            answer => $"expected a refusal, the request was accepted: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException",
                "1 validation error detected: Invalid ConditionExpression: " +
                "Incorrect operand type for operator or function; " +
                "operator or function: begins_with, operand type: SS")),
            $"a String Set prefix operand to begins_with answered {Py.Repr(got)}");

        var held = (await ddb.ConsistentItem(name, key))!;
        Ensure(
            Py.Equal(held["state"], S("draft")),
            $"state moved to {Py.Repr(held["state"])} although the update was refused");

        // Neighbour: one element of that set, sent as a String, is a valid prefix the item has.
        await ddb.UpdateItemAsync(Update(S("archive/")));
        var moved = (await ddb.ConsistentItem(name, key))!;
        Ensure(
            Py.Equal(moved["state"], S("filed")),
            $"the String prefix condition held but state is {Py.Repr(moved["state"])}, expected 'filed'");
    }
}
