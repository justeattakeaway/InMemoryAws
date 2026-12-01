// Translated from behavioral/dynamodb/check_partiql_empty_parameter_list_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-empty-parameter-list-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlEmptyParameterListRejected
{
    private const string Check = "partiql-empty-parameter-list-rejected";

    /// <summary>
    /// A PartiQL Parameters list must hold at least one value: an empty list is refused on
    /// ExecuteStatement, BatchExecuteStatement and ExecuteTransaction and writes nothing, while
    /// the same INSERT with Parameters omitted, and a one-value list, both work.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-empty-parameter-list-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // Config(parameter_validation=False): the .NET SDK doesn't validate client-side.
        var wire = ddb;
        var table = FidelityContext.UniqueName("sim2real-pqlp-");

        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTableOnceSettled(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        await ddb.PutItemAsync(table, Item(("pk", S("seed")), ("colour", S("teal"))));

        var insert = $"INSERT INTO \"{table}\" VALUE {{'pk': 'fresh', 'colour': 'amber'}}";
        static string Accepted(string answer) => $"the request was expected to be refused but was accepted: {answer}";

        var got = (await Refusal(() => wire.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = insert, Parameters = [] }), Accepted)).CodeAndMessage();
        var want = (
            "ValidationException",
            "1 validation error detected: Value '[]' at 'parameters' failed to satisfy constraint:" +
            " Member must have length greater than or equal to 1");
        Ensure(got == want, $"ExecuteStatement with Parameters=[] gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        got = (await Refusal(
            () => wire.BatchExecuteStatementAsync(new BatchExecuteStatementRequest
            {
                Statements = [new BatchStatementRequest { Statement = insert, Parameters = [] }],
            }),
            Accepted)).CodeAndMessage();
        want = (
            "ValidationException",
            "1 validation error detected: Value '[]' at 'statements.1.member.parameters' failed to" +
            " satisfy constraint: Member must have length greater than or equal to 1");
        Ensure(got == want, $"BatchExecuteStatement with Parameters=[] gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        got = (await Refusal(
            () => wire.ExecuteTransactionAsync(new ExecuteTransactionRequest
            {
                TransactStatements = [new ParameterizedStatement { Statement = insert, Parameters = [] }],
            }),
            Accepted)).CodeAndMessage();
        want = (
            "ValidationException",
            "1 validation error detected: Value '[]' at 'transactStatements.1.member.parameters'" +
            " failed to satisfy constraint: Member must have length greater than or equal to 1");
        Ensure(got == want, $"ExecuteTransaction with Parameters=[] gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        var absent = await ddb.ConsistentItem(table, Item(("pk", S("fresh"))));
        Ensure(absent is null, $"a refused INSERT still wrote an item: {Py.Repr(absent)}");

        // The legal neighbour: the identical statement with the list left out.
        await ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = insert });
        var written = await ddb.ConsistentItem(table, Item(("pk", S("fresh"))));
        Ensure(
            Py.Equal(written, Item(("pk", S("fresh")), ("colour", S("amber")))),
            $"the INSERT without Parameters left item {Py.Repr(written)}");

        // The boundary: exactly one parameter binds its placeholder.
        var found = await ddb.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"SELECT colour FROM \"{table}\" WHERE pk = ?",
            Parameters = [S("seed")],
            ConsistentRead = true,
        });
        Ensure(
            Py.Equal(found.Items, new[] { Item(("colour", S("teal"))) }),
            $"a one-parameter SELECT returned {Py.Repr(found.Items)}, expected the seed item's colour");
    }
}
