// Translated from behavioral/dynamodb/check_create_table_read_capacity_below_one_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-read-capacity-below-one-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableReadCapacityBelowOneRejected
{
    private const string Check = "create-table-read-capacity-below-one-rejected";

    // From a field: the SDK's analyzers refuse a literal value below the modelled minimum.
    private static readonly long ZeroUnits = 0;

    /// <summary>
    /// A provisioned CreateTable with ReadCapacityUnits 0 is refused and creates nothing, while
    /// ReadCapacityUnits 1, the floor, is accepted, read back as 1 and serves a strong read.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-read-capacity-below-one-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-rcufloor-");

        Task<CreateTableResponse> Create(long readUnits) => ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("sku", ScalarAttributeType.S)],
            KeySchema = [new("sku", KeyType.HASH)],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = readUnits, WriteCapacityUnits = 1 },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });

        var got = await DynamoDbTableChecks.RefusalOf(() => Create(ZeroUnits),
            answer => $"the call was expected to be refused but returned {answer}");
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value '0' at 'provisionedThroughput.readCapacityUnits' "
            + "failed to satisfy constraint: Member must have value greater than or equal to 1"),
            $"ReadCapacityUnits 0 was answered with {Py.Repr(got)}");
        var absent = await ddb.DescribeTableRefusal(table);
        Ensure(absent == DynamoDbTableChecks.TableNotFound(table), $"after the refused create, DescribeTable answered {Py.Repr(absent)}");

        await Create(1);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 90));
        var desc = await ddb.AwaitTableActive(table);
        var units = (desc.ProvisionedThroughput.ReadCapacityUnits, desc.ProvisionedThroughput.WriteCapacityUnits);
        Ensure(units == (1, 1), $"the accepted table reads back (read, write) units {Py.Repr(units)}");
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = Item(("sku", S("s-9")), ("qty", N("4"))) });
        var item = await ddb.ConsistentItem(table, Item(("sku", S("s-9"))));
        Ensure(Py.Equal(item, Item(("sku", S("s-9")), ("qty", N("4")))),
            $"an item written at one read unit reads back as {Py.Repr(item)}");
    }
}
