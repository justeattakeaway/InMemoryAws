// Translated from behavioral/dynamodb/check_restore_from_backup_global_index_override_absent_from_backup_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbRestoreChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTableChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.restore-from-backup-global-index-override-absent-from-backup-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class RestoreFromBackupGlobalIndexOverrideAbsentFromBackupRejected
{
    private const string Check = "restore-from-backup-global-index-override-absent-from-backup-rejected";
    private const double BudgetS = 1200;
    private const string Message =
        "Invalid Request: Index by-spine does not match a secondary index that existed in the source " +
        "table and cannot be created during the restore operation";

    [GeneratedRegex(@"^Requested resource not found: Table: sim2real-gsix-dst-\S+ not found$")]
    private static partial Regex Absent();

    /// <summary>
    /// A restore cannot add an index: a GlobalSecondaryIndexOverride naming an index the backed-up
    /// table never had is refused and creates no table, while the same restore with an empty
    /// override succeeds and serves the backed-up item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.restore-from-backup-global-index-override-absent-from-backup-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var source = FidelityContext.UniqueName("sim2real-gsix-src-");
        var target = FidelityContext.UniqueName("sim2real-gsix-dst-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = source,
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("sk", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("sk", KeyType.RANGE)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTableOnceRestored(ctx, ddb, source));
        await Poll(ctx, () => Status(ddb, source), s => s == "ACTIVE", "source ACTIVE", 300);
        var item = Item(("pk", S("shelf")), ("sk", S("spine-7")), ("title", S("atlas")));
        await ddb.PutItemAsync(source, item);
        // A table this new may still be enabling continuous backups.
        var arn = (await ddb.CreateBackupRetrying(source, FidelityContext.UniqueName("sim2real-gsix-bk-"), pause: attempt => Math.Pow(2, Math.Min(attempt, 4)))).BackupArn;
        ctx.OnCleanup(DropBackup(ddb, arn));
        await Poll(ctx, () => ddb.BackupStatus(arn), s => s == "AVAILABLE", "backup AVAILABLE", 600);

        // Registered before the refused call, so a target that wrongly starts the restore is cleaned up.
        ctx.OnCleanup(DropTableOnceRestored(ctx, ddb, target));
        var got = (await Refusal(
            () => ddb.RestoreTableFromBackupAsync(new RestoreTableFromBackupRequest
            {
                TargetTableName = target,
                BackupArn = arn,
                GlobalSecondaryIndexOverride =
                [
                    new GlobalSecondaryIndex
                    {
                        IndexName = "by-spine",
                        KeySchema = [new KeySchemaElement("sk", KeyType.HASH)],
                        Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                    },
                ],
            }),
            reply => $"expected a refusal, the call was accepted: {reply}")).CodeAndMessage();
        Ensure(got == ("ValidationException", Message), $"an override adding an index answered {Py.Repr(got)}");
        var absent = (await Refusal(() => ddb.DescribeTableAsync(target), reply => $"expected a refusal, the call was accepted: {reply}")).CodeAndMessage();
        Ensure(
            absent.Code == "ResourceNotFoundException" && Absent().IsMatch(absent.Message ?? string.Empty),
            $"after the refused restore DescribeTable answered {Py.Repr(absent)}");

        await ddb.RestoreTableFromBackupAsync(new RestoreTableFromBackupRequest { TargetTableName = target, BackupArn = arn, GlobalSecondaryIndexOverride = [] });
        await Poll(ctx, () => Status(ddb, target), s => s == "ACTIVE", "restored table ACTIVE", BudgetS);
        var restored = (await ddb.DescribeTableAsync(target)).Table;
        Ensure(
            restored.GlobalSecondaryIndexes is null,
            $"the restored table lists global indexes {Py.Repr(restored.GlobalSecondaryIndexes?.Select(i => i.IndexName).ToList())}");
        var stored = await ddb.ConsistentItem(target, Item(("pk", S("shelf")), ("sk", S("spine-7"))));
        Ensure(Py.Equal(stored, item), $"the restored table holds {Py.Repr(stored)} under the backed-up key, expected {Py.Repr(item)}");
    }
}
