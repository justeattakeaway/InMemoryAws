// Translated from behavioral/dynamodb/check_create_table_zero_write_capacity_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-zero-write-capacity-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableZeroWriteCapacityRejected
{
    private const string Check = "create-table-zero-write-capacity-rejected";

    // From a field: the SDK's analyzers refuse a literal value below the modelled minimum.
    private static readonly long ZeroUnits = 0;

    private static CreateTableRequest Spec(string name, long wcu) => new()
    {
        TableName = name,
        KeySchema = [new("acct", KeyType.HASH)],
        AttributeDefinitions = [new("acct", ScalarAttributeType.S)],
        BillingMode = BillingMode.PROVISIONED,
        ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = wcu },
        Tags = [new Tag { Key = "sim2real", Value = Check }],
    };

    /// <summary>
    /// A provisioned CreateTable with WriteCapacityUnits 0, below the minimum of 1, is refused
    /// with ValidationException and creates nothing; the same table at 1 WCU is created ACTIVE.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-zero-write-capacity-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var raw = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-behav-wcu0-");
        // Registered before the refused create: a target that accepts it leaves a table behind.
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, name, waitMaxAttempts: 60));
        var got = await DynamoDbTableChecks.RefusalOf(() => raw.CreateTableAsync(Spec(name, ZeroUnits)),
            answer => $"the request was accepted instead of refused: {answer}");
        (string?, string?) want = (
            "ValidationException",
            "1 validation error detected: Value '0' at 'provisionedThroughput.writeCapacityUnits' "
            + "failed to satisfy constraint: Member must have value greater than or equal to 1");
        Ensure(got == want, $"CreateTable with WCU 0 answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        var absent = await ddb.DescribeTableRefusal(name);
        Ensure(absent == DynamoDbTableChecks.TableNotFound(name), $"after the refused create DescribeTable answered {Py.Repr(absent)}, expected not-found");

        var created = (await ddb.CreateTableAsync(Spec(name, 1))).TableDescription;
        Ensure(created.ProvisionedThroughput.WriteCapacityUnits == 1,
            $"CreateTable at 1 WCU echoed {Py.Repr((created.ProvisionedThroughput.ReadCapacityUnits, created.ProvisionedThroughput.WriteCapacityUnits))}");
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(180);
        TableDescription table;
        while (true)
        {
            table = (await ddb.DescribeTableAsync(name)).Table;
            if (table.TableStatus?.Value == "ACTIVE")
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table at 1 WCU never reached ACTIVE: {Py.Repr(table.TableStatus)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var throughput = table.ProvisionedThroughput;
        Ensure((throughput.ReadCapacityUnits, throughput.WriteCapacityUnits) == (1, 1),
            $"DescribeTable reports throughput {Py.Repr((throughput.ReadCapacityUnits, throughput.WriteCapacityUnits))}, expected 1 RCU and 1 WCU");
        await ddb.PutItemAsync(new PutItemRequest { TableName = name, Item = Item(("acct", S("a-1")), ("note", S("one write unit"))) });
        var item = await ddb.ConsistentItem(name, Item(("acct", S("a-1"))));
        Ensure(Py.Equal(item, Item(("acct", S("a-1")), ("note", S("one write unit")))),
            $"the 1-WCU table did not serve back the written item: {Py.Repr(item)}");
    }
}
