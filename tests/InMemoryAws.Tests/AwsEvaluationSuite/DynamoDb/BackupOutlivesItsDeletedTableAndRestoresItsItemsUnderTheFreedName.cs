// Translated from behavioral/dynamodb/check_backup_outlives_its_deleted_table_and_restores_its_items_under_the_freed_name.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTableChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.backup-outlives-its-deleted-table-and-restores-its-items-under-the-freed-name</summary>
[Category("AwsEvaluationSuite")]
public sealed class BackupOutlivesItsDeletedTableAndRestoresItsItemsUnderTheFreedName
{
    private const string Check = "backup-outlives-its-deleted-table-and-restores-its-items-under-the-freed-name";
    private const double RestoreWaitSeconds = 1500.0;
    private static readonly string[] ListedStates = ["AVAILABLE", "CREATING"];
    private static readonly Dictionary<string, Dictionary<string, AttributeValue>> Rows = new(StringComparer.Ordinal)
    {
        ["alpha"] = Item(("pk", S("alpha")), ("qty", N("3")), ("tags", SS("red", "blue"))),
        ["bravo"] = Item(("pk", S("bravo")), ("qty", N("-41.5")), ("blob", B([0x00, 0x01, 0x02]))),
        ["charlie"] = Item(("pk", S("charlie")), ("nested", M(("depth", L(Bool(true)))))),
    };

    /// <summary>
    /// An on-demand backup outlives its source table: ListBackups still lists it by the table's
    /// name, and restoring it under the freed name brings back every item as written.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Restore.Tutorial.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_ListBackups.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.backup-outlives-its-deleted-table-and-restores-its-items-under-the-freed-name")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bkout-");
        var backupName = FidelityContext.UniqueName("sim2real-bkout-b-");

        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => DropTableOnceCreated(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var original = (await ddb.DescribeTableAsync(table)).Table;
        foreach (var row in Rows.Values)
        {
            await ddb.PutItemAsync(table, row);
        }

        // A new table refuses CreateBackup until its continuous backups report ENABLED.
        await UntilReached(
            async () => (await ddb.DescribeContinuousBackupsAsync(new DescribeContinuousBackupsRequest { TableName = table }))
                .ContinuousBackupsDescription.ContinuousBackupsStatus?.Value,
            s => s == "ENABLED",
            Cap(ctx, 300.0, 60.0, 10.0),
            "continuous backups ENABLED",
            s => s);

        var details = (await ddb.CreateBackupAsync(new CreateBackupRequest { TableName = table, BackupName = backupName })).BackupDetails;
        var arn = details.BackupArn;
        ctx.OnCleanup(() => DropBackupOnceFree(ddb, arn));
        Ensure(
            Regex.IsMatch(
                arn,
                $"^arn:aws[a-z-]*:dynamodb:{Regex.Escape(ctx.Region)}:{ctx.Account}:table/" +
                $"{Regex.Escape(table)}/backup/[0-9]+-[0-9a-f]+\\z"),
            $"CreateBackup returned a BackupArn of unexpected shape (length {arn.Length})");
        Ensure(
            ListedStates.Contains(details.BackupStatus?.Value),
            $"CreateBackup answered status {Py.Repr(details.BackupStatus)}");

        var summary = (await UntilReached(
            () => Listed(ddb, table, arn),
            s => s is not null && s.BackupStatus?.Value == "AVAILABLE",
            Cap(ctx, 300.0, 60.0, 10.0),
            "the backup listed as AVAILABLE",
            Shown))!;
        Ensure(
            (summary.BackupName, summary.TableName, summary.BackupType?.Value) == (backupName, table, "USER"),
            $"ListBackups summarised the backup as {Py.Repr(Shown(summary))}");

        await ddb.DeleteTableAsync(table);
        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 150);
        var refused = await RefusalOf(
            () => ddb.DescribeTableAsync(table),
            answer => $"expected a refusal, the call returned {answer}");
        Ensure(refused == TableNotFound(table), $"the deleted table was described as {Py.Repr(refused)}");

        var after = (await UntilReached(
            () => Listed(ddb, table, arn),
            s => s is not null,
            Cap(ctx, 120.0, 60.0, 10.0),
            "the backup still listed under the deleted table's name",
            Shown))!;
        Ensure(
            after.BackupStatus?.Value == "AVAILABLE",
            $"the backup of the deleted table lists as {Py.Repr(after.BackupStatus)}, expected AVAILABLE");
        var source = (await ddb.DescribeBackupAsync(new DescribeBackupRequest { BackupArn = arn })).BackupDescription.SourceTableDetails;
        Ensure(
            (source.TableName, source.TableId) == (table, original.TableId),
            "DescribeBackup no longer names the deleted source table: " +
            $"name {Py.Repr(source.TableName)}, id matches {Py.Repr(source.TableId == original.TableId)}");

        var restored = (await ddb.RestoreTableFromBackupAsync(new RestoreTableFromBackupRequest { TargetTableName = table, BackupArn = arn })).TableDescription;
        ctx.OnCleanup(() => DropTableOnceCreated(ddb, table));
        Ensure(restored.RestoreSummary.SourceBackupArn == arn, "the restore names a different source backup");

        var live = await UntilReached(
            async () => (await ddb.DescribeTableAsync(table)).Table,
            t => t.TableStatus?.Value == "ACTIVE",
            Cap(ctx, RestoreWaitSeconds, 60.0, 10.0),
            "the restored table ACTIVE",
            t => t.TableStatus?.Value);
        Ensure(live.TableArn == original.TableArn, "the restored table carries another ARN");
        Ensure(
            live.TableId != original.TableId,
            "the restored table kept the deleted table's TableId; a restore creates a new table");

        foreach (var (key, row) in Rows)
        {
            var got = await ddb.ConsistentItem(table, Item(("pk", S(key))));
            Ensure(
                got is not null && Py.Equal(WithSortedSets(got), WithSortedSets(row)),
                $"restored item {Py.Repr(key)} reads {Py.Repr(got)}, written as {Py.Repr(row)}");
        }

        var keys = (await SeededTable.ScanAll(ddb, table)).Items.Select(item => item["pk"].S).ToHashSet(StringComparer.Ordinal);
        Ensure(keys.SetEquals(Rows.Keys), $"the restored table holds keys {Py.Repr(Sorted(keys))}, expected {Py.Repr(Sorted(Rows.Keys))}");
    }

    /// <summary>Read until <paramref name="done"/>(value); raise naming the last value when the deadline passes.</summary>
    private static Task<T> UntilReached<T>(Func<Task<T>> read, Func<T, bool> done, double capSeconds, string what, Func<T, object?> shown) =>
        Until(read, done, capSeconds, value => $"{what} not reached within {capSeconds:0}s; last read {Py.Repr(shown(value))}");

    /// <summary>Delete <paramref name="name"/> once it is no longer being created or restored, then wait until it is gone.</summary>
    private static async Task DropTableOnceCreated(IAmazonDynamoDB ddb, string name)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var status = await DynamoDbRestoreChecks.Status(ddb, name);
            if (status is null or "DELETING")
            {
                break;
            }

            if (status != "CREATING")
            {
                try
                {
                    await ddb.DeleteTableAsync(name);
                    break;
                }
                catch (ResourceNotFoundException)
                {
                    return;
                }
                catch (ResourceInUseException)
                {
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(30.0, 2.0 * Math.Pow(2, attempt))));
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 120);
    }

    /// <summary>Delete the backup; one still held by a restore answers BackupInUseException, so back off.</summary>
    private static async Task DropBackupOnceFree(IAmazonDynamoDB ddb, string arn)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            try
            {
                await ddb.DeleteBackupAsync(new DeleteBackupRequest { BackupArn = arn });
                return;
            }
            catch (BackupNotFoundException)
            {
                return;
            }
            catch (BackupInUseException) when (attempt != 7)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(30.0, 2.0 * Math.Pow(2, attempt))));
        }
    }

    /// <summary>The ListBackups summary for <paramref name="arn"/> among the backups of <paramref name="table"/>, every page read.</summary>
    private static async Task<BackupSummary?> Listed(IAmazonDynamoDB ddb, string table, string arn)
    {
        BackupSummary? found = null;
        foreach (var summary in await ddb.ListTableBackups(table))
        {
            Ensure(
                ListedStates.Contains(summary.BackupStatus?.Value),
                $"ListBackups returned a backup in status {Py.Repr(summary.BackupStatus)}, " +
                $"outside {Py.Repr(ListedStates)}");
            if (summary.BackupArn == arn)
            {
                found = summary;
            }
        }

        return found;
    }

    private static Dictionary<string, object?>? Shown(BackupSummary? summary) => summary is null ? null : new()
    {
        ["TableName"] = summary.TableName,
        ["BackupArn"] = summary.BackupArn,
        ["BackupName"] = summary.BackupName,
        ["BackupStatus"] = summary.BackupStatus?.Value,
        ["BackupType"] = summary.BackupType?.Value,
    };
}
