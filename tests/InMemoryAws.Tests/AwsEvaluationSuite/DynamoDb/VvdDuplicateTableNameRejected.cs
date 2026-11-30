// Translated from behavioral/dynamodb/check_vvd_duplicate_table_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.vvd-duplicate-table-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class VvdDuplicateTableNameRejected
{
    private static async Task<TableDescription> Active(IAmazonDynamoDB ddb, string name)
    {
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 60);
        return (await ddb.DescribeTableAsync(name)).Table;
    }

    /// <summary>Delete the table, waiting out CREATING first; any other failure raises so a leak is visible.</summary>
    private static async Task Drop(IAmazonDynamoDB ddb, string name)
    {
        await Active(ddb, name);
        try
        {
            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }
    }

    /// <summary>
    /// A duplicate CreateTable against a still-CREATING table is refused with a distinct
    /// "still in use: Table is being created" message, not the "already exists" one an ACTIVE
    /// duplicate gets, and the in-flight original settles with its own schema untouched.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.vvd-duplicate-table-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-vvd-dup-");
        ctx.OnCleanup(() => Drop(ddb, name));
        var created = (await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new("PK", ScalarAttributeType.S), new("SK", ScalarAttributeType.S)],
            KeySchema = [new("PK", KeyType.HASH), new("SK", KeyType.RANGE)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
        })).TableDescription;
        Ensure(created.TableStatus?.Value == "CREATING",
            $"the table is already {Py.Repr(created.TableStatus)} right after CreateTable returned; "
            + "the race this check targets needs it still in flight");

        var (code, message) = await TableInventory.Error(() => ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            AttributeDefinitions = [new("id", ScalarAttributeType.N)],
            KeySchema = [new("id", KeyType.HASH)],
        }));
        Ensure(code == "ResourceInUseException", $"a duplicate CreateTable against a CREATING table raised {Py.Repr(code)}");
        var expected = $"Attempt to change a resource which is still in use: Table is being created: {name}";
        Ensure(message == expected, $"expected the message {Py.Repr(expected)}, got {Py.Repr(message)}");

        var settled = await Active(ddb, name);
        var keys = settled.KeySchema.Select(k => (k.AttributeName, k.KeyType?.Value)).ToList();
        Ensure(keys.SequenceEqual([("PK", (string?)"HASH"), ("SK", "RANGE")]), $"the refused duplicate changed the keys to {Py.Repr(keys)}");
        Ensure(settled.TableId == created.TableId, $"the table id moved from {Py.Repr(created.TableId)} to {Py.Repr(settled.TableId)}");
    }
}
