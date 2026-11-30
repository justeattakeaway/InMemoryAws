// Translated from behavioral/dynamodb/check_execute_transaction_empty_parameters_list_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-transaction-empty-parameters-list-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteTransactionEmptyParametersListRejected
{
    private const string Check = "execute-transaction-empty-parameters-list-rejected";

    /// <summary>
    /// ExecuteTransaction refuses a statement whose Parameters list is present but empty, and the
    /// whole transaction writes nothing; the same statement with one parameter commits.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.execute-transaction-empty-parameters-list-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // Config(parameter_validation=False): the .NET SDK doesn't validate client-side.
        var table = FidelityContext.UniqueName("sim2real-pqtx-");

        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var literal = $"INSERT INTO \"{table}\" VALUE {{'sku': 'lamp', 'qty': 1}}";
        var placeholder = $"INSERT INTO \"{table}\" VALUE {{'sku': 'desk', 'qty': ?}}";

        var got = (await Refusal(
            () => ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest
            {
                TransactStatements =
                [
                    new ParameterizedStatement { Statement = literal },
                    new ParameterizedStatement { Statement = placeholder, Parameters = [] },
                ],
            }),
            reply => $"expected a refusal, got a successful reply {reply}")).CodeAndMessage();
        var want = (
            "ValidationException",
            "1 validation error detected: Value '[]' at 'transactStatements.2.member.parameters' " +
            "failed to satisfy constraint: Member must have length greater than or equal to 1");
        Ensure(got == want, $"an empty Parameters list answered {Py.Repr(got)}, expected {Py.Repr(want)}");

        var lamp = await Stored(ddb, table, "lamp");
        var desk = await Stored(ddb, table, "desk");
        Ensure(lamp is null && desk is null, $"the refused transaction left items behind: {Py.Repr(new Dictionary<string, object?> { ["lamp"] = lamp, ["desk"] = desk })}");

        await ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest
        {
            TransactStatements =
            [
                new ParameterizedStatement { Statement = literal },
                new ParameterizedStatement { Statement = placeholder, Parameters = [N("4")] },
            ],
        });

        lamp = await Stored(ddb, table, "lamp");
        desk = await Stored(ddb, table, "desk");
        Ensure(
            Py.Equal(lamp, Item(("sku", S("lamp")), ("qty", N("1")))) && Py.Equal(desk, Item(("sku", S("desk")), ("qty", N("4")))),
            $"after the one-parameter commit the table holds {Py.Repr(new Dictionary<string, object?> { ["lamp"] = lamp, ["desk"] = desk })}");
    }

    private static Task<Dictionary<string, AttributeValue>?> Stored(IAmazonDynamoDB ddb, string table, string sku) =>
        ddb.ConsistentItem(table, Item(("sku", S(sku))));
}
