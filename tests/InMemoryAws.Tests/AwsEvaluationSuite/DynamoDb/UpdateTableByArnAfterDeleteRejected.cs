// Translated from behavioral/dynamodb/check_update_table_by_arn_after_delete_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-by-arn-after-delete-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableByArnAfterDeleteRejected
{
    private const string Check = "update-table-by-arn-after-delete-rejected";

    private static Task<(string? Code, string? Message)> Rejection<T>(Func<Task<T>> call)
        where T : class =>
        DynamoDbTableChecks.RefusalOf(call, answer => $"expected the call to be refused, it returned {answer}");

    /// <summary>Poll DescribeTable until the table is ACTIVE with the given deletion protection.</summary>
    private static async Task<TableDescription> Settled(IAmazonDynamoDB ddb, string name, bool isProtected)
    {
        TableDescription? last = null;
        for (var i = 0; i < 25; i++)
        {
            last = (await ddb.DescribeTableAsync(name)).Table;
            if (last.TableStatus?.Value == "ACTIVE" && last.DeletionProtectionEnabled == isProtected)
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"table never settled ACTIVE with protection={(isProtected ? "True" : "False")}: {Py.Repr(last?.TableStatus)}");
    }

    /// <summary>Turn deletion protection off if the table still exists, delete it and wait until it is gone.</summary>
    private static async Task UnprotectAndDrop(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            if ((await ddb.DescribeTableAsync(name)).Table.DeletionProtectionEnabled == true)
            {
                await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = name, DeletionProtectionEnabled = false });
                await Settled(ddb, name, false);
            }

            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>
    /// UpdateTable addressed by the table ARN changes the live table, and once the table is deleted
    /// the same ARN, and the bare name, are refused as not found while the item reads fail alike.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-by-arn-after-delete-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddbua-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(() => UnprotectAndDrop(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var arn = (await ddb.DescribeTableAsync(table)).Table.TableArn;
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = Item(("id", S("row-1")), ("note", S("kept"))) });

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = arn, DeletionProtectionEnabled = true });
        var on = await Settled(ddb, table, true);
        Ensure(on.TableArn == arn, "the ARN-addressed update landed on a table with a different ARN");
        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = arn, DeletionProtectionEnabled = false });
        await Settled(ddb, table, false);
        await ddb.DeleteTableAsync(arn);
        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 90);

        (string?, string?) missing = ("ResourceNotFoundException", $"Requested resource not found: Table: {table} not found");
        var byArn = await Rejection(() => ddb.UpdateTableAsync(new UpdateTableRequest { TableName = arn, DeletionProtectionEnabled = true }));
        Ensure(byArn == missing, $"UpdateTable by ARN on the deleted table gave {Py.Repr(byArn)}, wanted {Py.Repr(missing)}");
        var byName = await Rejection(() => ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, DeletionProtectionEnabled = true }));
        Ensure(byName == missing, $"UpdateTable by name on the deleted table gave {Py.Repr(byName)}");
        var read = await Rejection(() => ddb.GetItemAsync(new GetItemRequest { TableName = arn, Key = Item(("id", S("row-1"))) }));
        Ensure(read == ("ResourceNotFoundException", "Requested resource not found"), $"GetItem by ARN on the deleted table gave {Py.Repr(read)}");
    }
}
