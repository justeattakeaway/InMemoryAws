// Translated from behavioral/dynamodb/check_execute_statement_select_past_one_rcu_names_table_read_reason_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-statement-select-past-one-rcu-names-table-read-reason-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteStatementSelectPastOneRcuNamesTableReadReasonRejected
{
    private const string Check = "execute-statement-select-past-one-rcu-names-table-read-reason-rejected";
    // About 370 KB: a strongly consistent read of it costs about 93 read units.
    private static readonly string Blob = new('r', 378_000);
    private const int ReadCap = 15;
    private const string ThrottleText =
        "The level of configured provisioned throughput for the table was exceeded. " +
        "Consider increasing your provisioning level with the UpdateTable API.";

    /// <summary>
    /// Strongly consistent PartiQL SELECTs of a large item on a 1-RCU table are refused with
    /// ProvisionedThroughputExceededException naming the table's read limit; on demand the same SELECT reads it.
    /// The on-demand re-read is the restore leg: the refused SELECT answers once the read limit is lifted.
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "provisioned throughput is never enforced, so a 1-RCU table serves every ~93-unit SELECT")]
    [DisplayName("dynamodb.execute-statement-select-past-one-rcu-names-table-read-reason-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // The SDK does not retry these reads, so the first refusal is what the check sees.
        var single = ctx.DynamoClient(maxAttempts: 1);
        var table = FidelityContext.UniqueName("sim2real-esrcu-");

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
        var arn = made.TableDescription.TableArn;
        await DynamoDbCapacityChecks.Settle(ddb, table, "PROVISIONED", DynamoDbCapacityChecks.Window(ctx, 180.0));

        await ddb.PutItemAsync(table, Item(("pk", S("tiny")), ("cargo", S("t"))));
        // Legal neighbour: a SELECT of a one-unit item on the same table answers.
        var tiny = await Select(single, table, "tiny");
        Ensure(Py.Equal(tiny, new[] { Item(("pk", S("tiny")), ("cargo", S("t"))) }), $"the small SELECT returned {Py.Repr(tiny)}");

        await ddb.PutItemAsync(table, Item(("pk", S("bulky")), ("cargo", S(Blob))));

        var answered = 0;
        AwsError? refused = null;
        var stored = new[] { Item(("pk", S("bulky")), ("cargo", S(Blob))) };
        for (var i = 0; i < ReadCap; i++)
        {
            var (rows, error) = await FidelityContext.Capture(() => Select(single, table, "bulky"));
            if (error is not null)
            {
                refused = error;
                break;
            }

            answered++;
            Ensure(Py.Equal(rows, stored), $"SELECT {answered} of the large item returned {rows!.Count} row(s), not the stored item");
        }

        Ensure(refused is not null, $"{ReadCap} strongly consistent SELECTs of a ~370 KB item all answered on a 1-RCU table");
        var got = refused.CodeAndMessage();
        Ensure(got == ("ProvisionedThroughputExceededException", ThrottleText), $"the over-capacity SELECT was refused with {Py.Repr(got)}");
        var named = ((refused.Exception as ProvisionedThroughputExceededException)?.ThrottlingReasons ?? [])
            .Select(r => (r.Reason, r.Resource == arn)).ToList();
        Ensure(
            named.SequenceEqual([("TableReadProvisionedThroughputExceeded", true)]),
            $"ThrottlingReasons were {Py.Repr(named)} as (reason, names this table); expected one " +
            "TableReadProvisionedThroughputExceeded entry for the table");

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, BillingMode = BillingMode.PAY_PER_REQUEST });
        await DynamoDbCapacityChecks.Settle(ddb, table, "PAY_PER_REQUEST", DynamoDbCapacityChecks.Window(ctx, 300.0));
        var again = await Select(single, table, "bulky");
        Ensure(Py.Equal(again, stored), $"the same SELECT on the on-demand table returned {again.Count} row(s), not the stored item");
    }

    private static async Task<List<Dictionary<string, AttributeValue>>> Select(IAmazonDynamoDB client, string table, string pk) =>
        (await client.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"SELECT pk, cargo FROM \"{table}\" WHERE pk = ?",
            Parameters = [S(pk)],
            ConsistentRead = true,
        })).Items;
}
