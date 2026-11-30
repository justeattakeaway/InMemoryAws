// Translated from behavioral/dynamodb/check_create_table_billing_mode_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-billing-mode-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableBillingModeOutsideEnumRejected
{
    private const string Check = "create-table-billing-mode-outside-enum-rejected";

    private static CreateTableRequest Spec(string name, string billingMode) => new()
    {
        TableName = name,
        AttributeDefinitions = [new("id", ScalarAttributeType.S)],
        KeySchema = [new("id", KeyType.HASH)],
        Tags = [new Tag { Key = "sim2real", Value = Check }],
        BillingMode = billingMode,
    };

    /// <summary>
    /// BillingMode is a case-sensitive enum: a camel-cased spelling is refused and no table appears,
    /// while PAY_PER_REQUEST under the same name yields an on-demand table that serves reads and writes.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-billing-mode-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-bm-enum-");
        // Net for a create that should be refused: a target that accepts it leaves a table behind.
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, name, waitMaxAttempts: 25));
        var got = await DynamoDbTableChecks.RefusalOf(() => ddb.CreateTableAsync(Spec(name, "PayPerRequest")),
            answer => $"the call was expected to be refused but returned {answer}");
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value 'PayPerRequest' at 'billingMode' failed to satisfy "
            + "constraint: Member must satisfy enum value set: [PROVISIONED, PAY_PER_REQUEST]"),
            $"camel-cased BillingMode answered {Py.Repr(got)}");
        var absent = await ddb.DescribeTableRefusal(name);
        Ensure(absent == DynamoDbTableChecks.TableNotFound(name), $"after the refused create, DescribeTable answered {Py.Repr(absent)}");

        await ddb.CreateTableAsync(Spec(name, "PAY_PER_REQUEST"));
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, name, waitMaxAttempts: 25));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 60);
        var table = (await ddb.DescribeTableAsync(name)).Table;
        Ensure(table.TableStatus?.Value == "ACTIVE", $"table status is {Py.Repr(table.TableStatus)}");
        var mode = table.BillingModeSummary?.BillingMode?.Value;
        Ensure(mode == "PAY_PER_REQUEST", $"BillingModeSummary reports {Py.Repr(mode)}");
        var throughput = table.ProvisionedThroughput;
        var units = (throughput.ReadCapacityUnits, throughput.WriteCapacityUnits);
        Ensure(units == (0, 0), $"an on-demand table reports provisioned units {Py.Repr(units)}");
        await ddb.PutItemAsync(new PutItemRequest { TableName = name, Item = Item(("id", S("row-1")), ("qty", N("7"))) });
        var item = await ddb.ConsistentItem(name, Item(("id", S("row-1"))));
        Ensure(Py.Equal(item, Item(("id", S("row-1")), ("qty", N("7")))), $"read back {Py.Repr(item)}");
    }
}
