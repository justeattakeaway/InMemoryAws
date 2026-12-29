// Translated from behavioral/dynamodb/check_second_restore_onto_a_target_a_restore_is_creating_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.second-restore-onto-a-target-a-restore-is-creating-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SecondRestoreOntoATargetARestoreIsCreatingRejected
{
    private const string Check = "second-restore-onto-a-target-a-restore-is-creating-rejected";
    private const double RestoreWaitSeconds = 1500.0;

    private static readonly Dictionary<string, AttributeValue>[] Seeded =
    [
        Item(("pk", S("order-1")), ("total", N("12"))),
        Item(("pk", S("order-2")), ("total", N("7")), ("note", S("gift"))),
    ];

    /// <summary>
    /// A RestoreTableFromBackup onto a target another restore is still creating is refused
    /// TableInUseException naming that backup, later TableAlreadyExistsException; the first completes.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_RestoreTableFromBackup.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.second-restore-onto-a-target-a-restore-is-creating-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var source = FidelityContext.UniqueName("sim2real-rstdup-src-");
        var target = FidelityContext.UniqueName("sim2real-rstdup-dst-");

        await ddb.CreateKeyedTable(source, "pk", Check);
        ctx.OnCleanup(() => RemoveTable(ddb, source));
        await ddb.WaitForTableExists(source, delaySeconds: 2, maxAttempts: 90);
        foreach (var row in Seeded)
        {
            await ddb.PutItemAsync(source, row);
        }

        // A new table refuses CreateBackup until its continuous backups report ENABLED.
        await WaitFor(
            async () => (await ddb.DescribeContinuousBackupsAsync(new DescribeContinuousBackupsRequest { TableName = source }))
                .ContinuousBackupsDescription.ContinuousBackupsStatus?.Value,
            s => s == "ENABLED",
            DeadlineSeconds(ctx, 300.0),
            "continuous backups ENABLED",
            s => Py.Repr(s));

        var arn = (await ddb.CreateBackupAsync(new CreateBackupRequest
        {
            TableName = source,
            BackupName = FidelityContext.UniqueName("sim2real-rstdup-b-"),
        })).BackupDetails.BackupArn;
        ctx.OnCleanup(() => RemoveBackup(ddb, arn));
        Ensure(
            Regex.IsMatch(
                arn,
                $@"\Aarn:aws[a-z-]*:dynamodb:{Regex.Escape(ctx.Region)}:{ctx.Account}:table/" +
                $@"{Regex.Escape(source)}/backup/[0-9]+-[0-9a-f]+\z",
                RegexOptions.CultureInvariant),
            $"CreateBackup returned a BackupArn of unexpected shape (length {arn.Length})");
        await WaitFor(
            () => ddb.BackupStatus(arn),
            s => s == "AVAILABLE",
            DeadlineSeconds(ctx, 300.0),
            "backup AVAILABLE",
            s => Py.Repr(s));

        Task<RestoreTableFromBackupResponse> Restore() =>
            ddb.RestoreTableFromBackupAsync(new RestoreTableFromBackupRequest { TargetTableName = target, BackupArn = arn });

        static string Accepted(string output) => $"the call was accepted where a refusal was expected: {output}";

        var first = (await Restore()).TableDescription;
        ctx.OnCleanup(() => RemoveTable(ddb, target));
        Ensure(first.TableName == target, $"the first restore created {Py.Repr(first.TableName)}");
        Ensure(
            first.RestoreSummary.SourceBackupArn == arn,
            "the first restore names a different source backup");
        var firstId = first.TableId;

        // Sent at once, while the first restore is still creating the target: refused as in use.
        var refused = (await Refusal(Restore, Accepted)).CodeAndMessage();
        Ensure(
            refused == (
                "TableInUseException",
                $"Table: {target} is already being restored from backup: {arn}"),
            $"the second restore onto the still-restoring target was answered {Py.Repr(refused)}");

        var live = await WaitFor(
            async () => (await ddb.DescribeTableAsync(target)).Table,
            t => t.TableStatus?.Value == "ACTIVE",
            DeadlineSeconds(ctx, RestoreWaitSeconds),
            "restored table ACTIVE",
            t => Py.Repr(t.TableStatus));
        Ensure(
            live.TableId == firstId,
            "the table at the target name is not the one the first restore created");
        var rows = (await SeededTable.ScanAll(ddb, target)).Items;
        Ensure(
            rows.Count == Seeded.Length && Seeded.All(want => rows.Exists(r => Py.Equal(r, want))),
            $"the restored table holds {Py.Repr(rows)}, expected exactly the seeded items");

        refused = (await Refusal(Restore, Accepted)).CodeAndMessage();
        Ensure(
            refused == ("TableAlreadyExistsException", $"Table already exists: {target}"),
            $"a restore onto the now ACTIVE restored table was answered {Py.Repr(refused)}");
        var again = (await ddb.DescribeTableAsync(target)).Table;
        Ensure(
            (again.TableStatus?.Value, again.TableId) == ("ACTIVE", firstId),
            $"the refused restore disturbed the restored table: status {Py.Repr(again.TableStatus)}, " +
            $"same id {Py.Repr(again.TableId == firstId)}");
    }

    /// <summary><paramref name="wantSeconds"/>, or less when the runner has less time left (keeping a margin for teardown).</summary>
    private static double DeadlineSeconds(FidelityContext ctx, double wantSeconds) =>
        Math.Max(10.0, Math.Min(wantSeconds, ctx.TimeLeftSeconds - 60.0));

    /// <summary>Poll <paramref name="read"/> every 2 s until <paramref name="ok"/> holds; raise with the last value on timeout.</summary>
    private static Task<T> WaitFor<T>(Func<Task<T>> read, Func<T, bool> ok, double limitSeconds, string label, Func<T, string> show) =>
        SeededTable.Poll(
            read,
            ok,
            limitSeconds,
            failure: seen => $"{label}: not reached in {limitSeconds:0}s, last saw {show(seen)}");

    private static async Task<string?> TableStatus(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            return (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
        }
        catch (ResourceNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Delete the table once its create or restore has finished, then wait for it to vanish.</summary>
    private static async Task RemoveTable(IAmazonDynamoDB ddb, string name)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var status = await TableStatus(ddb, name);
            if (status is null or "DELETING")
            {
                break;
            }

            if (status != "CREATING")
            {
                var error = await FidelityContext.CaptureError(() => ddb.DeleteTableAsync(name));
                if (error is null)
                {
                    break;
                }

                if (error.Code == "ResourceNotFoundException")
                {
                    return;
                }

                if (error.Code != "ResourceInUseException")
                {
                    throw error.Exception;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(30.0, 2.0 * Math.Pow(2, attempt))));
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 120);
    }

    /// <summary>Delete the backup, backing off while a restore still uses it (BackupInUseException).</summary>
    private static async Task RemoveBackup(IAmazonDynamoDB ddb, string arn)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => ddb.DeleteBackupAsync(new DeleteBackupRequest { BackupArn = arn }));
            if (error is null || error.Code == "BackupNotFoundException")
            {
                return;
            }

            if (error.Code != "BackupInUseException" || attempt == 7)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(30.0, 2.0 * Math.Pow(2, attempt))));
        }
    }
}
