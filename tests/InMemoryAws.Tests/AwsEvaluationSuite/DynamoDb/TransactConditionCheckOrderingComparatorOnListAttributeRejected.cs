// Translated from behavioral/dynamodb/check_transact_condition_check_ordering_comparator_on_list_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-condition-check-ordering-comparator-on-list-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactConditionCheckOrderingComparatorOnListAttributeRejected
{
    private const string Check = "transact-condition-check-ordering-comparator-on-list-attribute-rejected";

    private static (string?, string?) OperandRefusal(string op) => (
        "ValidationException",
        "Invalid ConditionExpression: Incorrect operand type for operator or function; " +
        $"operator or function: {op}, operand type: L");

    /// <summary>
    /// A TransactWriteItems ConditionCheck ordering a stored list against a list value is refused
    /// for its operand type and commits none of the transaction's Put; a size() bound on the same
    /// list lets the identical transaction commit.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-condition-check-ordering-comparator-on-list-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-txlst-");
        await ddb.CreateKeyedTable(table, "shelf", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var guardKey = Item(("shelf", S("aisle-3")));
        var bins = L(N("4"), N("9"));
        await ddb.PutItemAsync(table, Item(("shelf", S("aisle-3")), ("bins", bins)));
        var newKey = Item(("shelf", S("aisle-4")));
        var newItem = Item(("shelf", S("aisle-4")), ("bins", L()));

        Task<TransactWriteItemsResponse> Transact(string condition, Dictionary<string, AttributeValue> values) =>
            ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems =
                [
                    new TransactWriteItem
                    {
                        ConditionCheck = new ConditionCheck
                        {
                            TableName = table, Key = guardKey, ConditionExpression = condition, ExpressionAttributeValues = values,
                        },
                    },
                    new TransactWriteItem { Put = new Put { TableName = table, Item = newItem } },
                ],
            });

        Task<Dictionary<string, AttributeValue>?> Read(Dictionary<string, AttributeValue> key) => ddb.ConsistentItem(table, key);

        foreach (var op in new[] { "<", ">=" })
        {
            var got = (await Refusal(
                () => Transact($"bins {op} :other", Item((":other", L(N("5"))))),
                answer => $"the transaction was expected to be refused but it committed: {answer}")).CodeAndMessage();
            Ensure(
                got == OperandRefusal(op),
                $"ConditionCheck 'bins {op} :other' with a list value answered {Py.Repr(got)}, expected {Py.Repr(OperandRefusal(op))}");
            var absent = await Read(newKey);
            Ensure(absent is null, $"after the refused transaction ({op}) the Put's item exists: {Py.Repr(absent)}");
        }

        await Transact("size(bins) < :cap", Item((":cap", N("3"))));
        var written = await Read(newKey);
        Ensure(Py.Equal(written, newItem), $"the committed transaction wrote {Py.Repr(written)}, expected {Py.Repr(newItem)}");
        var guard = await Read(guardKey);
        Ensure(Py.Equal(guard, Item(("shelf", S("aisle-3")), ("bins", bins))), $"the checked item changed to {Py.Repr(guard)}");
    }
}
