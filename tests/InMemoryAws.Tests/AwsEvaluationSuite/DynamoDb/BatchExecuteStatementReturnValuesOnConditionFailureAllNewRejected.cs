// Translated from behavioral/dynamodb/check_batch_execute_statement_return_values_on_condition_failure_all_new_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-execute-statement-return-values-on-condition-failure-all-new-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchExecuteStatementReturnValuesOnConditionFailureAllNewRejected
{
    private const string Check = "batch-execute-statement-return-values-on-condition-failure-all-new-rejected";

    /// <summary>
    /// A PartiQL batch statement takes only ALL_OLD or NONE as its condition-failure return: ALL_NEW
    /// refuses the whole batch unapplied; with ALL_OLD the failed statement returns the stored item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-execute-statement-return-values-on-condition-failure-all-new-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pbatch-rv-");
        await ddb.CreateKeyedTable(table, "ref", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 25));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var original = Item(("ref", S("order-a")), ("state", S("open")));
        await ddb.PutItemAsync(table, original);

        BatchStatementRequest Insert() => new() { Statement = $"INSERT INTO \"{table}\" VALUE {{'ref': 'order-b', 'state': 'new'}}" };
        var guarded = $"UPDATE \"{table}\" SET state = 'shipped' WHERE ref = 'order-a' AND state = 'paid'";

        var got = (await Refusal(
            () => ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest
            {
                Statements =
                [
                    Insert(),
                    new BatchStatementRequest { Statement = guarded, ReturnValuesOnConditionCheckFailure = new ReturnValuesOnConditionCheckFailure("ALL_NEW") },
                ],
            }),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "1 validation error detected: Value 'ALL_NEW' at " +
                "'statements.2.member.returnValuesOnConditionCheckFailure' failed to satisfy " +
                "constraint: Member must satisfy enum value set: [ALL_OLD, NONE]"),
            $"ALL_NEW on a batch statement answered {Py.Repr(got)}");
        var leaked = await Stored(ddb, table, "order-b");
        Ensure(leaked is null, $"the refused batch still inserted {Py.Repr(leaked)}");

        var responses = (await ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest
        {
            Statements =
            [
                Insert(),
                new BatchStatementRequest { Statement = guarded, ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD },
            ],
        })).Responses;
        Ensure(responses.Count == 2, $"expected one response per statement, got {Py.Repr(responses.Select(r => r.Error))}");
        Ensure(responses[0].Error is null, $"the INSERT reported {Py.Repr(responses[0].Error)}");
        var error = responses[1].Error;
        Ensure(error is not null, $"the guarded UPDATE reported no error: {Py.Repr(responses[1].Item)}");
        Ensure(
            error.Code?.Value == "ConditionalCheckFailed" && error.Message == "The conditional request failed" && Py.Equal(error.Item, original),
            $"the failed condition reported {Py.Repr((error.Code?.Value, error.Message, error.Item))}");

        // A batch is not a transaction: the INSERT stands beside the failed UPDATE.
        var after = (await Stored(ddb, table, "order-b"), await Stored(ddb, table, "order-a"));
        Ensure(
            Py.Equal(after.Item1, Item(("ref", S("order-b")), ("state", S("new")))) && Py.Equal(after.Item2, original),
            $"after the batch the items read {Py.Repr(after)}");
    }

    private static Task<Dictionary<string, AttributeValue>?> Stored(IAmazonDynamoDB ddb, string table, string reference) =>
        ddb.ConsistentItem(table, Item(("ref", S(reference))));
}
