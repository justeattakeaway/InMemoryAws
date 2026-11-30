// Translated from behavioral/dynamodb/check_partiql_update_arithmetic_on_null_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-arithmetic-on-null-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateArithmeticOnNullAttributeRejected
{
    private const string Check = "partiql-update-arithmetic-on-null-attribute-rejected";

    /// <summary>
    /// A PartiQL UPDATE whose SET adds to an attribute stored as NULL is refused and changes
    /// nothing; the same statement against a Number attribute of that item applies the sum.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-reference.update.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-arithmetic-on-null-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqnull-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: Math.Max(5, (int)(ctx.TimeLeftSeconds / 4)));

        var key = Item(("id", S("pq-row")));
        await ddb.PutItemAsync(table, Item(("id", S("pq-row")), ("blank", Null()), ("total", N("20"))));

        var (code, message) = (await Refusal(
            () => ddb.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"UPDATE \"{table}\" SET blank = blank + ? WHERE id = ?",
                Parameters = [N("2"), S("pq-row")],
            }),
            reply => $"the statement was expected to be refused but it returned {reply}")).CodeAndMessage();
        Ensure(
            (code, message) == ("ValidationException", IncorrectOperandType),
            $"PartiQL SET blank = blank + ? with blank stored as NULL answered {Py.Repr((code, message))}, " +
            $"expected ('ValidationException', {Py.Repr(IncorrectOperandType)})");

        var same = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(same, Item(("id", S("pq-row")), ("blank", Null()), ("total", N("20")))),
            $"the refused PartiQL UPDATE changed the item to {Py.Repr(same)}");

        // The legal neighbour: the same statement shape on the Number attribute.
        await ddb.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"UPDATE \"{table}\" SET total = total + ? WHERE id = ?",
            Parameters = [N("2"), S("pq-row")],
        });
        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, Item(("id", S("pq-row")), ("blank", Null()), ("total", N("22")))),
            $"the accepted PartiQL UPDATE left {Py.Repr(final)}, expected total 22 and blank still NULL");
    }
}
