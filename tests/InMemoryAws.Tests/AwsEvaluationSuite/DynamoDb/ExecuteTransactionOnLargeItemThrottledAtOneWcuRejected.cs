// Translated from behavioral/dynamodb/check_execute_transaction_on_large_item_throttled_at_one_wcu_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-transaction-on-large-item-throttled-at-one-wcu-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteTransactionOnLargeItemThrottledAtOneWcuRejected
{
    private const string Check = "execute-transaction-on-large-item-throttled-at-one-wcu-rejected";

    private static readonly string Padding = new('z', 380_000);

    // A transactional write is billed twice: once to prepare and once to commit.
    private const double TxnWcu = 744.0;
    private const int MaxTransactions = 8;

    private const string Throttled =
        "The level of configured provisioned throughput for the table was exceeded. "
        + "Consider increasing your provisioning level with the UpdateTable API.";

    private static Task<ExecuteTransactionResponse> Increment(IAmazonDynamoDB ddb, string table, string key) =>
        ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest
        {
            TransactStatements =
            [
                new ParameterizedStatement
                {
                    Statement = $"UPDATE \"{table}\" SET bumps = bumps + ? WHERE pk = ?",
                    Parameters = [N("1"), S(key)],
                },
            ],
            ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL,
        });

    /// <summary>
    /// A PartiQL transaction on a large item bills twice its size, so on a 1-WCU table it is soon
    /// refused with ProvisionedThroughputExceededException naming the table, and the refused
    /// transaction leaves the stored counter at the number of committed transactions.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/transaction-apis.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "provisioned throughput is never enforced, so transactions on a large item against a 1-WCU table are never throttled")]
    [DisplayName("dynamodb.execute-transaction-on-large-item-throttled-at-one-wcu-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var once = ctx.DynamoClient(maxAttempts: 1);
        var ddb = ctx.Dynamo;

        var table = FidelityContext.UniqueName("sim2real-etwcu-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new("pk", KeyType.HASH)],
            AttributeDefinitions = [new("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var tableArn = (await ddb.DescribeTableAsync(table)).Table.TableArn;

        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = Item(("pk", S("light")), ("bumps", N("0"))) });
        // Legal neighbour: the same transaction on a small item costs two units and commits.
        var light = await Increment(once, table, "light");
        var lightUnits = (light.ConsumedCapacity ?? []).Select(c => c.CapacityUnits).ToList();
        Ensure(lightUnits.SequenceEqual([2.0]), $"a transaction on a small item was billed {Py.Repr(lightUnits)}");

        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = Item(("pk", S("heavy")), ("bumps", N("0")), ("pad", S(Padding))),
        });

        var committed = 0;
        AwsError? refusal = null;
        for (var i = 0; i < MaxTransactions; i++)
        {
            var (resp, error) = await FidelityContext.Capture(() => Increment(once, table, "heavy"));
            if (error is not null)
            {
                refusal = error;
                break;
            }

            committed++;
            var units = (resp!.ConsumedCapacity ?? []).Select(c => c.CapacityUnits).ToList();
            Ensure(units.SequenceEqual([TxnWcu]),
                $"transaction {committed} on the large item was billed {Py.Repr(units)}, expected [{TxnWcu:0.0}]");
        }

        Ensure(committed >= 1,
            "the first transaction on the ~372 KB item was refused on a fresh 1-WCU table, so its "
            + $"billed size was never returned: {Py.Repr(refusal?.CodeAndMessage())}");
        Ensure(refusal is not null,
            $"all {MaxTransactions} transactions on a ~372 KB item committed against a table "
            + "provisioned at 1 WCU");
        Ensure(refusal.Code == "ProvisionedThroughputExceededException",
            $"the over-capacity transaction was refused with {Py.Repr(refusal.Code)}: {Py.Repr(refusal.Message)}"
            + $", reasons {Py.Repr((refusal.Exception as TransactionCanceledException)?.CancellationReasons?.Select(r => (r.Code, r.Message)))}");
        Ensure(refusal.Message == Throttled, $"the refusal message was {Py.Repr(refusal.Message)}");
        var reasons = ((refusal.Exception as ProvisionedThroughputExceededException)?.ThrottlingReasons ?? [])
            .Select(r => (r.Reason, r.Resource)).ToList();
        Ensure(reasons.SequenceEqual([("TableWriteProvisionedThroughputExceeded", tableArn)]),
            $"ThrottlingReasons were {Py.Repr(reasons.Select(r => r.Reason))} naming "
            + $"{reasons.Count(r => r.Resource == tableArn)} of {reasons.Count} entries as this table; "
            + "expected one TableWriteProvisionedThroughputExceeded entry for the table");

        var heavy = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("heavy"))),
            ConsistentRead = true,
            ProjectionExpression = "bumps",
        })).Item;
        Ensure(Py.Equal(heavy["bumps"], N($"{committed}")),
            $"the large item's counter is {Py.Repr(heavy["bumps"])} after {committed} committed "
            + "transactions and one refused; a refused transaction must apply nothing");
        var lightNow = await ddb.ConsistentItem(table, Item(("pk", S("light"))));
        Ensure(Py.Equal(lightNow!["bumps"], N("1")), $"the small item's counter is {Py.Repr(lightNow["bumps"])}, expected 1");
    }
}
