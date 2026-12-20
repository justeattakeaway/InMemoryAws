// Translated from behavioral/dynamodb/check_execute_transaction_select_past_one_rcu_throttled_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-transaction-select-past-one-rcu-throttled-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteTransactionSelectPastOneRcuThrottledRejected
{
    private const string Check = "execute-transaction-select-past-one-rcu-throttled-rejected";
    // About 370 KB; a transactional read is billed two units per 4 KB.
    private static readonly string Heft = new('w', 378_000);
    private const double TxnRcu = 186.0;
    private const int ReadTxnCap = 10;
    private const string OverCapacity =
        "The level of configured provisioned throughput for the table was exceeded. " +
        "Consider increasing your provisioning level with the UpdateTable API.";

    /// <summary>
    /// A read-only PartiQL transaction on a large item bills two read units per 4 KB, so on a 1-RCU
    /// table it is soon refused with ProvisionedThroughputExceededException; on demand it reads again.
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "provisioned throughput is never enforced, so a 1-RCU table serves every 186-unit read transaction")]
    [DisplayName("dynamodb.execute-transaction-select-past-one-rcu-throttled-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // A single attempt per call, so the refusal is not retried away.
        var bare = ctx.DynamoClient(maxAttempts: 1);
        var table = FidelityContext.UniqueName("sim2real-etrcu-");

        var made = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        var tableArn = made.TableDescription.TableArn;
        await DynamoDbCapacityChecks.Settle(ddb, table, "PROVISIONED", DynamoDbCapacityChecks.Window(ctx, 180.0));

        await ddb.PutItemAsync(table, Item(("pk", S("slim")), ("heft", S("x"))));
        await ddb.PutItemAsync(table, Item(("pk", S("stout")), ("heft", S(Heft))));

        // Legal neighbour: the same read transaction on a small item costs two units and answers.
        var slim = await ReadTxn(bare, table, "slim");
        var slimItems = slim.Responses.Select(r => r.Item).ToList();
        Ensure(Py.Equal(slimItems, new[] { Item(("pk", S("slim")), ("heft", S("x"))) }), $"the small read transaction returned {Py.Repr(slimItems)}");
        var slimUnits = slim.ConsumedCapacity.Select(c => c.CapacityUnits).ToList();
        Ensure(slimUnits.SequenceEqual([2.0]), $"the small read transaction was billed {Py.Repr(slimUnits)}");

        var committed = 0;
        AwsError? refusal = null;
        var stored = new[] { Item(("pk", S("stout")), ("heft", S(Heft))) };
        for (var i = 0; i < ReadTxnCap; i++)
        {
            var (resp, error) = await FidelityContext.Capture(() => ReadTxn(bare, table, "stout"));
            if (error is not null)
            {
                refusal = error;
                break;
            }

            committed++;
            Ensure(
                Py.Equal(resp!.Responses.Select(r => r.Item).ToList(), stored),
                $"read transaction {committed} of the large item did not return the stored item");
            var units = resp.ConsumedCapacity.Select(c => c.CapacityUnits).ToList();
            Ensure(units.SequenceEqual([TxnRcu]), $"read transaction {committed} was billed {Py.Repr(units)}, expected [{TxnRcu:F1}]");
        }

        Ensure(refusal is not null, $"{ReadTxnCap} read transactions of a ~370 KB item all answered on a 1-RCU table");
        var got = refusal.CodeAndMessage();
        Ensure(
            got == ("ProvisionedThroughputExceededException", OverCapacity),
            $"the over-capacity read transaction was refused with {Py.Repr(got)}; " +
            $"CancellationReasons {Py.Repr(refusal.CancellationReasons()?.Select(DynamoDbTransactChecks.BotoReason).ToList())}");
        var reasons = ((refusal.Exception as ProvisionedThroughputExceededException)?.ThrottlingReasons ?? [])
            .Select(r => (r.Reason, r.Resource == tableArn)).ToList();
        Ensure(
            reasons.SequenceEqual([("TableReadProvisionedThroughputExceeded", true)]),
            $"ThrottlingReasons were {Py.Repr(reasons)} as (reason, names this table); expected one " +
            "TableReadProvisionedThroughputExceeded entry for the table");

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, BillingMode = BillingMode.PAY_PER_REQUEST });
        await DynamoDbCapacityChecks.Settle(ddb, table, "PAY_PER_REQUEST", DynamoDbCapacityChecks.Window(ctx, 300.0));
        var again = await ReadTxn(bare, table, "stout");
        Ensure(
            Py.Equal(again.Responses.Select(r => r.Item).ToList(), stored),
            "the same read transaction on the on-demand table did not return the stored item");
    }

    private static Task<ExecuteTransactionResponse> ReadTxn(IAmazonDynamoDB client, string table, string pk) =>
        client.ExecuteTransactionAsync(new ExecuteTransactionRequest
        {
            TransactStatements = [new ParameterizedStatement { Statement = $"SELECT pk, heft FROM \"{table}\" WHERE pk = ?", Parameters = [S(pk)] }],
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
        });
}
