// Translated from behavioral/dynamodb/check_update_item_contains_set_operand_against_set_path_is_false.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-contains-set-operand-against-set-path-is-false</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemContainsSetOperandAgainstSetPathIsFalse
{
    private const string Check = "update-item-contains-set-operand-against-set-path-is-false";

    /// <summary>
    /// contains on a String Set matches one element: a String Set operand is parsed but never an
    /// element, even one equal to the stored set, so the write is refused unapplied; the element applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-contains-set-operand-against-set-path-is-false")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-cntset-");
        await ddb.CreateKeyedTable(table, "team", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("team", S("platform")));
        string[] members = ["ana", "kofi", "lin"];
        var stored = Item(("team", S("platform")), ("members", SS(members)));
        await ddb.PutItemAsync(table, stored);

        Task<UpdateItemResponse> ApproveIfMember(AttributeValue operand) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET approved = :yes",
            ConditionExpression = "contains(#m, :who)",
            ExpressionAttributeNames = Names(("#m", "members")),
            ExpressionAttributeValues = Item((":who", operand), (":yes", Bool(true))),
        });

        foreach (var (label, operand) in new[] { ("a one-element subset", SS("kofi")), ("the whole stored set", SS(members)) })
        {
            var got = await RefusedWith(() => ApproveIfMember(operand), answer => $"the call should have been refused but was applied: {answer}");
            Ensure(
                Py.Equal(got, ConditionFailed),
                $"contains(members, {label} as a String Set) answered {Py.Repr(got)}, expected {Py.Repr(ConditionFailed)}");
        }

        var unchanged = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(WithSortedSets(unchanged), WithSortedSets(stored)), $"the refused writes changed the item to {Py.Repr(unchanged)}");

        // The legal neighbour: the set's element type as the operand.
        await ApproveIfMember(S("kofi"));
        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(WithSortedSets(final), WithSortedSets(new Dictionary<string, AttributeValue>(stored) { ["approved"] = Bool(true) })),
            $"contains(members, 'kofi') did not apply its write; the item reads {Py.Repr(final)}");
    }
}
