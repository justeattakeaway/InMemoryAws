// Translated from behavioral/dynamodb/check_backup_by_table_arn_describes_source_table.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.backup-by-table-arn-describes-source-table</summary>
[Category("AwsEvaluationSuite")]
public sealed class BackupByTableArnDescribesSourceTable
{
    private const string Check = "backup-by-table-arn-describes-source-table";
    private const double BackupWaitSeconds = 300;

    /// <summary>
    /// A backup requested with the table's ARN is described with the name it was given and
    /// the source table's name, ARN, id, key schema and billing mode, and is gone once deleted.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.backup-by-table-arn-describes-source-table")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(BackupWaitSeconds);
        var table = FidelityContext.UniqueName("sim2real-bkarn-");
        var backupName = FidelityContext.UniqueName("sim2real-bk.arn_");
        List<KeySchemaElement> keySchema = [new("tenant", KeyType.HASH), new("seq", KeyType.RANGE)];

        var created = (await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("tenant", ScalarAttributeType.S), new("seq", ScalarAttributeType.N)],
            KeySchema = keySchema,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).TableDescription;
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var source = (await ddb.DescribeTableAsync(table)).Table;
        var tableArn = created.TableArn;

        var details = await ddb.CreateBackupRetrying(tableArn, backupName);
        var backupArn = details.BackupArn;
        ctx.OnCleanup(DynamoDbTableChecks.DropBackup(ddb, backupArn));
        Ensure(backupArn.StartsWith($"{tableArn}/backup/", StringComparison.Ordinal),
            $"backup ARN of {backupArn.Length} characters is not under the table ARN");
        Ensure(details.BackupName == backupName, $"create named it {Py.Repr(details.BackupName)}");

        var remaining = (deadline - FidelityTime.UtcNow).TotalSeconds;
        var desc = await ddb.AwaitBackupAvailable(backupArn, remaining, status => $"backup stayed {Py.Repr(status)}");
        var got = desc.BackupDetails;
        Ensure((got.BackupArn, got.BackupName, got.BackupType?.Value) == (backupArn, backupName, "USER"),
            $"backup details were name {Py.Repr(got.BackupName)}, type {Py.Repr(got.BackupType)}");
        var src = desc.SourceTableDetails;
        Ensure(src.TableName == table, $"source table named {Py.Repr(src.TableName)}");
        Ensure(src.TableArn == tableArn, "source table ARN differs from the table's own ARN");
        Ensure(src.TableId == source.TableId, "source table id differs from DescribeTable's");
        Ensure(Py.Equal(DynamoDbTableChecks.KeySchemaDicts(src.KeySchema), DynamoDbTableChecks.KeySchemaDicts(keySchema)),
            $"source key schema was {Py.Repr(DynamoDbTableChecks.KeySchemaDicts(src.KeySchema))}");
        Ensure(src.BillingMode?.Value == "PAY_PER_REQUEST", $"billing mode was {Py.Repr(src.BillingMode)}");

        var listed = (await ddb.ListTableBackups(table)).Where(b => b.BackupArn == backupArn).ToList();
        var pairs = listed.Select(b => (b.BackupName, b.TableName)).ToList();
        Ensure(pairs.SequenceEqual([(backupName, table)]), $"ListBackups showed {Py.Repr(pairs)}");

        await ddb.DeleteBackupAsync(new DeleteBackupRequest { BackupArn = backupArn });
        var gone = await DynamoDbItemChecks.Refusal(
            () => ddb.DescribeBackupAsync(new DescribeBackupRequest { BackupArn = backupArn }),
            answer => $"expected the backup to be gone, it was described as {answer}");
        Ensure(gone.CodeAndMessage() == ("BackupNotFoundException", $"Backup not found: {backupArn}"),
            $"describing the deleted backup gave code {Py.Repr(gone.Code)}, message of {gone.Message?.Length} characters");
    }
}
