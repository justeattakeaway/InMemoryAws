// Translated from behavioral/dynamodb/check_update_item_aliased_bracketed_name_in_two_clauses_overlap_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-aliased-bracketed-name-in-two-clauses-overlap-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAliasedBracketedNameInTwoClausesOverlapRejected
{
    private const string Check = "update-item-aliased-bracketed-name-in-two-clauses-overlap-rejected";

    private const string Overlap =
        "1 validation error detected: Invalid UpdateExpression: Two document paths overlap with " +
        "each other; must remove or " +
        "rewrite one of these paths; path one: [shelf[2]], path two: [shelf[2]]";

    /// <summary>
    /// SET and REMOVE through one alias for the name 'shelf[2]' overlap and are refused with the
    /// literal name as a single path element; SET on it beside REMOVE shelf[2] of the list applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-aliased-bracketed-name-in-two-clauses-overlap-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-brovl-");
        await ddb.CreateKeyedTable(table, "aisle", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("aisle", S("north")));
        var shelf = L(N("10"), N("20"), N("30"));
        await ddb.PutItemAsync(table, Item(("aisle", S("north")), ("shelf", shelf), ("shelf[2]", N("5"))));
        var alias = Names(("#odd", "shelf[2]"));

        Task<Dictionary<string, AttributeValue>?> Stored() => ddb.ConsistentItem(table, key);

        var got = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET #odd = :n REMOVE #odd",
                ExpressionAttributeNames = alias,
                ExpressionAttributeValues = Item((":n", N("6"))),
            }),
            answer => $"the update was expected to be refused but returned {answer}");
        Ensure(
            Py.Equal(got, ("ValidationException", Overlap)),
            $"SET and REMOVE of the aliased name answered {Py.Repr(got)}, expected {Py.Repr(Overlap)}");
        var item = await Stored();
        Ensure(
            Py.Equal(item, Item(("aisle", S("north")), ("shelf", shelf), ("shelf[2]", N("5")))),
            $"the refused update must leave the item as written: {Py.Repr(item)}");

        // Legal neighbour: the list element shelf[2] is a different path from the literal name.
        var applied = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #odd = :n REMOVE shelf[2]",
            ExpressionAttributeNames = alias,
            ExpressionAttributeValues = Item((":n", N("6"))),
            ReturnValues = ReturnValue.ALL_NEW,
        });
        var want = Item(("aisle", S("north")), ("shelf", L(N("10"), N("20"))), ("shelf[2]", N("6")));
        Ensure(
            Py.Equal(applied.Attributes, want),
            "SET of the literal name beside REMOVE of the list element returned " +
            $"{Py.Repr(applied.Attributes)}, expected {Py.Repr(want)}");
        item = await Stored();
        Ensure(Py.Equal(item, want), $"the applied update stored {Py.Repr(item)}, expected {Py.Repr(want)}");
    }
}
