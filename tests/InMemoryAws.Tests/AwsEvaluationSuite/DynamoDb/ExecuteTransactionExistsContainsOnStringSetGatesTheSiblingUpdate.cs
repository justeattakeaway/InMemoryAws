// Translated from behavioral/dynamodb/check_execute_transaction_exists_contains_on_string_set_gates_the_sibling_update.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-transaction-exists-contains-on-string-set-gates-the-sibling-update</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteTransactionExistsContainsOnStringSetGatesTheSiblingUpdate
{
    private const string Check = "execute-transaction-exists-contains-on-string-set-gates-the-sibling-update";

    /// <summary>
    /// An ExecuteTransaction EXISTS check whose WHERE uses contains() on a String Set lets the
    /// sibling UPDATE commit when the set holds the element, and cancels it when it does not.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-reference.multiplestatements.transactions.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.contains.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.execute-transaction-exists-contains-on-string-set-gates-the-sibling-update")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-etx-exists-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.UntilActive(table, Cap(ctx, 180.0, 60.0, 10.0), seen => $"the table was still {Py.Repr(seen)} at the deadline");

        await ddb.PutItemAsync(table, Item(("id", S("policy")), ("labels", SS("approved", "public"))));
        await ddb.PutItemAsync(table, Item(("id", S("doc")), ("state", S("draft"))));

        Task<ExecuteTransactionResponse> Guarded(string label, string state) => ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest
        {
            TransactStatements =
            [
                new ParameterizedStatement
                {
                    Statement = $"EXISTS(SELECT * FROM \"{table}\" WHERE \"id\" = ? " +
                        "AND contains(\"labels\", ?))",
                    Parameters = [S("policy"), S(label)],
                },
                new ParameterizedStatement
                {
                    Statement = $"UPDATE \"{table}\" SET \"state\" = ? WHERE \"id\" = ?",
                    Parameters = [S(state), S("doc")],
                },
            ],
        });

        async Task<AttributeValue?> DocState() => (await ddb.ConsistentItem(table, Item(("id", S("doc")))))?.GetValueOrDefault("state");

        await Guarded("approved", "published");
        var first = await DocState();
        Ensure(
            Py.Equal(first, S("published")),
            $"with 'approved' in the labels set the update left state at {Py.Repr(first)}");

        var err = await Refusal(
            () => Guarded("approve", "withdrawn"),
            result => $"the guarded transaction committed although it should not: {result}");
        var expected = (
            "TransactionCanceledException",
            "Transaction cancelled, please refer cancellation reasons for specific reasons " +
            "[ConditionalCheckFailed, None]");
        var got = err.CodeAndMessage();
        Ensure(got == expected, $"a non-member label answered {Py.Repr(got)}, expected {Py.Repr(expected)}");
        var reasons = (err.CancellationReasons() ?? []).Select(r => ((string?)r.Code, (string?)r.Message)).ToList();
        Ensure(
            reasons.SequenceEqual([("ConditionalCheckFailed", "The conditional request failed"), ("None", null)]),
            $"cancellation reasons were {Py.Repr(reasons)}");
        var final = await DocState();
        Ensure(
            Py.Equal(final, S("published")),
            $"the cancelled transaction still moved state to {Py.Repr(final)}");
    }
}
