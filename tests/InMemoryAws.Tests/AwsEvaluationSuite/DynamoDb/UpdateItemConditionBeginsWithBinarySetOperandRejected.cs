// Translated from behavioral/dynamodb/check_update_item_condition_begins_with_binary_set_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-begins-with-binary-set-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionBeginsWithBinarySetOperandRejected
{
    private const string Check = "update-item-condition-begins-with-binary-set-operand-rejected";

    /// <summary>
    /// begins_with refuses a Binary Set prefix operand and leaves the item untouched, while the
    /// same bytes as a single Binary operand are accepted and apply the update.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-begins-with-binary-set-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwbs-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("blob-row")));
        await ddb.PutItemAsync(table, Item(("id", S("blob-row")), ("payload", B([0x01, 0x02, 0x03, 0x04])), ("hits", N("0"))));

        Task<UpdateItemResponse> Bump(AttributeValue operand) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD hits :one",
            ConditionExpression = "begins_with(payload, :pre)",
            ExpressionAttributeValues = Item((":one", N("1")), (":pre", operand)),
        });

        async Task<string> Hits() => (await ddb.ConsistentItem(table, key))!["hits"].N;

        // A set holding the matching prefix is not a prefix: the expression is refused as typed.
        var got = (await Refusal(
            () => Bump(BS([0x01, 0x02])),
            answer => $"expected a refusal, but the call succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, (
                "ValidationException",
                "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for " +
                "operator or function; operator or function: begins_with, operand type: BS")),
            $"begins_with with a Binary Set operand answered {Py.Repr(got)}");
        var hits = await Hits();
        Ensure(hits == "0", $"the refused update moved hits to {Py.Repr(hits)}, expected '0'");

        // The legal neighbour: the same two bytes as one Binary value match and the ADD applies.
        await Bump(B([0x01, 0x02]));
        hits = await Hits();
        Ensure(hits == "1", $"a matching Binary prefix left hits at {Py.Repr(hits)}, expected '1'");
    }
}
