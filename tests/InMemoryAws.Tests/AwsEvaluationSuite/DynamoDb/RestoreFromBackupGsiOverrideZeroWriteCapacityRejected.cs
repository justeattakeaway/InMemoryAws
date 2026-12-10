// Translated from behavioral/dynamodb/check_restore_from_backup_gsi_override_zero_write_capacity_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.restore-from-backup-gsi-override-zero-write-capacity-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreFromBackupGsiOverrideZeroWriteCapacityRejected
{
    private const string Check = "restore-from-backup-gsi-override-zero-write-capacity-rejected";
    private const string Index = "by_owner";

    // A field, not a literal: the SDK's analyzer refuses a literal below the model's minimum.
    private static readonly long ZeroUnits = 0;

    /// <summary>
    /// A provisioned restore of an on-demand backup whose GSI override asks for 0 write capacity units
    /// is refused and creates no table; the same restore at the 1-unit floor yields a provisioned table
    /// whose index holds the overridden capacity and serves the backed-up item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.restore-from-backup-gsi-override-zero-write-capacity-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;

        // boto3's parameter_validation=False: the .NET client never checks the model's minimum.
        var unchecked_ = ctx.Dynamo;
        var source = FidelityContext.UniqueName("sim2real-ddb-rsgsi-src-");
        var zeroTarget = FidelityContext.UniqueName("sim2real-ddb-rsgsi-zero-");
        var floorTarget = FidelityContext.UniqueName("sim2real-ddb-rsgsi-one-");

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = source,
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("owner", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new KeySchemaElement("owner", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropTable(ddb, source));
        await Wait(ctx, $"table {source} becoming ACTIVE", () => TableAndIndexActive(ddb, source), 300);

        var item = Item(("pk", S("order-17")), ("owner", S("maria")), ("total", N("42")));
        await ddb.PutItemAsync(source, item);

        var backupArn = await CreateBackup(ddb, source);
        ctx.OnCleanup(() => DropBackup(ddb, backupArn));
        await Wait(
            ctx,
            "the backup becoming AVAILABLE",
            async () => (await ddb.DescribeBackupAsync(new DescribeBackupRequest { BackupArn = backupArn }))
                .BackupDescription.BackupDetails.BackupStatus == BackupStatus.AVAILABLE ? true : null,
            600);

        // The backup outlives its table; dropping the source here keeps the teardown short.
        await DropTable(ddb, source);

        ctx.OnCleanup(() => DropTable(ddb, zeroTarget));
        var error = await FidelityContext.CaptureError(() => unchecked_.RestoreTableFromBackupAsync(Restore(zeroTarget, backupArn, ZeroUnits)))
            ?? throw Fail("the restore was accepted but must be refused");
        var got = (error.Code, error.Message);
        var want = (
            "ValidationException",
            "1 validation error detected: Value '0' at " +
            "'globalSecondaryIndexOverride.1.member.provisionedThroughput.writeCapacityUnits' " +
            "failed to satisfy constraint: Member must have value greater than or equal to 1");
        Ensure(got == want, $"a GSI override with 0 write capacity units gave {Py.Repr(got)}, expected {Py.Repr(want)}");
        var absentError = await FidelityContext.CaptureError(() => ddb.DescribeTableAsync(zeroTarget))
            ?? throw Fail("the restore was accepted but must be refused");
        var absent = (absentError.Code, absentError.Message);
        Ensure(
            absent == ("ResourceNotFoundException", $"Requested resource not found: Table: {zeroTarget} not found"),
            $"the refused restore left a table behind: describing it gave {Py.Repr(absent)}");

        ctx.OnCleanup(() => DropTable(ddb, floorTarget));
        await ddb.RestoreTableFromBackupAsync(Restore(floorTarget, backupArn, 1));
        var restored = await Wait(ctx, $"restored table {floorTarget} becoming ACTIVE", () => TableAndIndexActive(ddb, floorTarget), 1500);
        var mode = restored.BillingModeSummary?.BillingMode?.Value ?? "PROVISIONED";
        Ensure(mode == "PROVISIONED", $"the restored table bills as {Py.Repr(mode)}, expected the overridden PROVISIONED");
        var throughput = (restored.GlobalSecondaryIndexes ?? []).ToDictionary(
            i => i.IndexName,
            i => (i.ProvisionedThroughput.ReadCapacityUnits, i.ProvisionedThroughput.WriteCapacityUnits));
        Ensure(
            throughput.Count == 1 && throughput.TryGetValue(Index, out var units) && units == (1L, 1L),
            $"restored index capacity (read, write) is {Py.Repr(throughput)}");

        var stored = (await ddb.GetItemAsync(new GetItemRequest { TableName = floorTarget, Key = Item(("pk", item["pk"])), ConsistentRead = true })).Item;
        Ensure(Py.Equal(stored, item), $"the restored table holds {Py.Repr(stored)} under the backed-up key, expected {Py.Repr(item)}");

        var viaIndex = await Wait(
            ctx,
            "the backed-up item appearing in the restored index",
            async () =>
            {
                var items = (await ddb.QueryAsync(new QueryRequest
                {
                    TableName = floorTarget,
                    IndexName = Index,
                    KeyConditionExpression = "#o = :o",
                    ExpressionAttributeNames = new Dictionary<string, string> { ["#o"] = "owner" },
                    ExpressionAttributeValues = Item((":o", item["owner"])),
                })).Items;
                return items is { Count: > 0 } ? items : null;
            },
            120);
        Ensure(Py.Equal(viaIndex, new List<Dictionary<string, AttributeValue>> { item }), $"querying the restored index for the owner returned {Py.Repr(viaIndex)}");
    }

    private static RestoreTableFromBackupRequest Restore(string target, string backupArn, long writeUnits) => new()
    {
        TargetTableName = target,
        BackupArn = backupArn,
        BillingModeOverride = BillingMode.PROVISIONED,
        ProvisionedThroughputOverride = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
        GlobalSecondaryIndexOverride =
        [
            new GlobalSecondaryIndex
            {
                IndexName = Index,
                KeySchema = [new KeySchemaElement("owner", KeyType.HASH)],
                Projection = new Projection { ProjectionType = ProjectionType.ALL },
                ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = writeUnits },
            },
        ],
    };

    private static async Task DropTable(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 150);
    }

    private static async Task DropBackup(IAmazonDynamoDB ddb, string arn)
    {
        try
        {
            await ddb.DeleteBackupAsync(new DeleteBackupRequest { BackupArn = arn });
        }
        catch (BackupNotFoundException)
        {
        }
    }

    /// <summary>Poll <paramref name="probe"/> until it returns something, within <paramref name="budgetSeconds"/> and the check's time.</summary>
    private static async Task<T> Wait<T>(FidelityContext ctx, string what, Func<Task<T?>> probe, double budgetSeconds)
        where T : class
    {
        var deadline = Math.Min(budgetSeconds, Math.Max(ctx.TimeLeftSeconds - 90, 30));
        var clock = FidelityTime.StartNew();
        var pause = 2.0;
        while (true)
        {
            if (await probe() is { } got)
            {
                return got;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{what} did not happen within its wait");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 20.0);
        }
    }

    private static Task Wait(FidelityContext ctx, string what, Func<Task<bool?>> probe, double budgetSeconds) =>
        Wait<object>(ctx, what, async () => await probe() == true ? new object() : null, budgetSeconds);

    /// <summary>CreateBackup, retried while a new table's backups are still being enabled.</summary>
    private static async Task<string> CreateBackup(IAmazonDynamoDB ddb, string table)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return (await ddb.CreateBackupAsync(new CreateBackupRequest { TableName = table, BackupName = $"{table}-bk" })).BackupDetails.BackupArn;
            }
            catch (ContinuousBackupsUnavailableException) when (attempt != 7)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(5 * Math.Pow(2, attempt), 60)));
        }
    }

    private static async Task<TableDescription?> TableAndIndexActive(IAmazonDynamoDB ddb, string name)
    {
        var table = (await ddb.DescribeTableAsync(name)).Table;
        var indexes = table.GlobalSecondaryIndexes ?? [];
        return table.TableStatus == TableStatus.ACTIVE && indexes.All(i => i.IndexStatus == IndexStatus.ACTIVE) ? table : null;
    }
}
