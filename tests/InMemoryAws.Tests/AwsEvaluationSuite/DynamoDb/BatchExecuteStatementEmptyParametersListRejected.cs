// Translated from behavioral/dynamodb/check_batch_execute_statement_empty_parameters_list_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-execute-statement-empty-parameters-list-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchExecuteStatementEmptyParametersListRejected
{
    private const string Check = "batch-execute-statement-empty-parameters-list-rejected";

    /// <summary>
    /// BatchExecuteStatement refuses a statement carrying an empty Parameters list and writes
    /// nothing, while the same literal INSERT with Parameters omitted is executed and stored.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-execute-statement-empty-parameters-list-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // The SDK refuses an empty list itself; the service must refuse it too. (The .NET SDK
        // doesn't validate client-side, so the one client sends both.)
        var table = FidelityContext.UniqueName("sim2real-bespar-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.UntilActive(table, 180, status => $"table never reached ACTIVE; last status {Py.Repr(status)}");

        var insert = $"INSERT INTO \"{table}\" VALUE {{'id': 'lit-1', 'note': 'literal'}}";
        var got = (await Refusal(
            () => ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest
            {
                Statements = [new BatchStatementRequest { Statement = insert, Parameters = [] }],
            }),
            answer => $"the request was expected to be refused but was accepted: {answer}")).CodeAndMessage();
        var expected = (
            "ValidationException",
            "1 validation error detected: Value '[]' at 'statements.1.member.parameters' failed to " +
            "satisfy constraint: Member must have length greater than or equal to 1");
        Ensure(got == expected, $"empty Parameters list: expected {Py.Repr(expected)}, got {Py.Repr(got)}");
        var before = await ddb.ConsistentItem(table, Item(("id", S("lit-1"))));
        Ensure(before is null, $"the refused batch still wrote the item: {Py.Repr(before)}");

        var answer = await ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest
        {
            Statements = [new BatchStatementRequest { Statement = insert }],
        });
        var results = answer.Responses;
        Ensure(
            results.Count == 1 && results[0].Error is null,
            $"the INSERT with Parameters omitted was not executed: {Py.Repr(results.Select(r => r.Error))}");
        var after = await ddb.ConsistentItem(table, Item(("id", S("lit-1"))));
        Ensure(
            Py.Equal(after, Item(("id", S("lit-1")), ("note", S("literal")))),
            $"after the accepted INSERT the stored item is {Py.Repr(after)}");
    }
}
