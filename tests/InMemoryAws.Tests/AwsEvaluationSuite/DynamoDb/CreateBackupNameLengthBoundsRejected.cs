// Translated from behavioral/dynamodb/check_create_backup_name_length_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-backup-name-length-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBackupNameLengthBoundsRejected
{
    private const string Check = "create-backup-name-length-bounds-rejected";

    /// <summary>
    /// CreateBackup takes a name of exactly 3 and of exactly 255 characters, and refuses 2 and 256
    /// with a validation error that leaves no backup behind for the table.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-backup-name-length-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var unchecked_ = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bkname-");

        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var shortest = "b3k";
        var longest = ("sim2real-" + new string('n', 255))[..255];
        var made = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in new[] { shortest, longest })
        {
            var details = await ddb.CreateBackupRetrying(table, name, attempts: 8, pause: attempt => Math.Pow(2, attempt));
            ctx.OnCleanup(DynamoDbTableChecks.DropBackup(ddb, details.BackupArn));
            Ensure(details.BackupName == name,
                $"a {name.Length}-character name came back as {details.BackupName.Length} characters");
            made[name] = details.BackupArn;
        }

        foreach (var arn in made.Values)
        {
            await AwaitAvailable(ddb, arn);
        }

        foreach (var name in new[] { "b2", longest + "n" })
        {
            var got = (await DynamoDbItemChecks.Refusal(
                () => unchecked_.CreateBackupAsync(new CreateBackupRequest { TableName = table, BackupName = name }),
                answer => $"the request was expected to be refused but returned {answer}")).CodeAndMessage();
            var bound = name.Length < 3 ? "greater than or equal to 3" : "less than or equal to 255";
            (string?, string?) expected = (
                "ValidationException",
                $"1 validation error detected: Value '{name}' at 'backupName' failed to satisfy "
                + $"constraint: Member must have length {bound}");
            Ensure(got == expected, $"a {name.Length}-character backup name answered {Py.Repr(got)}, expected {Py.Repr(expected)}");
        }

        var names = DynamoDbItemChecks.Sorted((await ddb.ListTableBackups(table)).Select(b => b.BackupName));
        Ensure(names.SequenceEqual(DynamoDbItemChecks.Sorted(made.Keys)),
            $"ListBackups for the table holds {Py.Repr(names.Select(n => n.Length))}-character names, "
            + "expected exactly the 3- and 255-character backups");
    }

    private static async Task AwaitAvailable(Amazon.DynamoDBv2.IAmazonDynamoDB ddb, string arn)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(180);
        while (true)
        {
            var status = await ddb.BackupStatus(arn);
            if (status == "AVAILABLE")
            {
                return;
            }

            Ensure(status == "CREATING", $"the backup reached {Py.Repr(status)}, expected AVAILABLE");
            Ensure(FidelityTime.UtcNow < deadline, "the backup was still CREATING after 180 s");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
