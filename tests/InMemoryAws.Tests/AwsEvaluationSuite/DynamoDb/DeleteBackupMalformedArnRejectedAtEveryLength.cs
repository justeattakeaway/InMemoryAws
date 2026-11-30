// Translated from behavioral/dynamodb/check_delete_backup_malformed_arn_rejected_at_every_length.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-backup-malformed-arn-rejected-at-every-length</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteBackupMalformedArnRejectedAtEveryLength
{
    private const string Check = "delete-backup-malformed-arn-rejected-at-every-length";
    private const int ArnMin = 37;
    private const int ArnMax = 1024;

    /// <summary>An ARN-shaped string of exactly <paramref name="length"/> characters.</summary>
    private static string Padded(string stem, int length)
    {
        Ensure(stem.Length < length, $"stem of {stem.Length} chars does not fit in {length}");
        return stem + new string('0', length - stem.Length);
    }

    private static async Task<(string? Code, string? Message)> Refusal<T>(Func<Task<T>> call)
        where T : class =>
        (await DynamoDbItemChecks.Refusal(call, answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();

    /// <summary>
    /// DeleteBackup answers a malformed BackupArn with the same format refusal on both sides of
    /// its 37 and 1024 length bounds, a well-formed unknown ARN with not-found, and keeps the backup.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-backup-malformed-arn-rejected-at-every-length")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var unchecked_ = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bkarn-");

        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = Item(("id", S("row-1")), ("n", N("7"))) });

        var backupArn = (await ddb.CreateBackupRetrying(table, table, attempts: 10,
            pause: attempt => Math.Min(Math.Pow(2, attempt + 1), 30))).BackupArn;
        ctx.OnCleanup(DynamoDbTableChecks.DropBackup(ddb, backupArn));

        // On-demand backups start CREATING; DeleteBackup needs one that has settled.
        string? status = null;
        for (var attempt = 0; ; attempt++)
        {
            Ensure(attempt < 40, $"backup never became AVAILABLE; last status {Py.Repr(status)}");
            status = await ddb.BackupStatus(backupArn);
            if (status == "AVAILABLE")
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 10)));
        }

        var stem = "arn:aws:dynamodb:" + ctx.Region + ":";
        var tooShort = Padded(stem, ArnMin - 1);
        var shortest = Padded(stem, ArnMin);
        var longest = Padded(stem, ArnMax);
        var tooLong = Padded(stem, ArnMax + 1);

        var answers = new List<(int Length, (string? Code, string? Message) Answer)>();
        foreach (var arn in new[] { tooShort, shortest, longest, tooLong })
        {
            answers.Add((arn.Length, await Refusal(() => unchecked_.DeleteBackupAsync(new DeleteBackupRequest { BackupArn = arn }))));
        }

        (string?, string?) malformed = ("ValidationException", "Invalid Backup ARN");
        Ensure(answers.All(a => a.Answer == malformed),
            $"malformed BackupArn answers by length were {Py.Repr(answers.ToDictionary(a => a.Length, a => (object?)a.Answer))}, "
            + $"expected {Py.Repr(answers.ToDictionary(a => a.Length, _ => (object?)malformed))}");

        // A well-formed ARN naming a backup id that was never minted passes the format check.
        var cut = backupArn.LastIndexOf("/backup/", StringComparison.Ordinal);
        var prefix = cut < 0 ? string.Empty : backupArn[..cut];
        var minted = cut < 0 ? backupArn : backupArn[(cut + "/backup/".Length)..];
        Ensure(prefix.Length > 0 && minted.Length > 0, $"BackupArn of {backupArn.Length} chars has no '/backup/' segment");
        var phantom = $"{prefix}/backup/01000000000000-0000abcd";
        var got = await Refusal(() => ddb.DeleteBackupAsync(new DeleteBackupRequest { BackupArn = phantom }));
        (string?, string?) want = ("BackupNotFoundException", $"Backup not found: {phantom}");
        Ensure(got == want, $"deleting a never-minted backup id answered {Py.Repr(got)}, expected {Py.Repr(want)}");

        status = await ddb.BackupStatus(backupArn);
        Ensure(status == "AVAILABLE", $"after the refused deletes the backup is {Py.Repr(status)}");

        var gone = (await ddb.DeleteBackupAsync(new DeleteBackupRequest { BackupArn = backupArn })).BackupDescription.BackupDetails;
        Ensure(gone.BackupStatus?.Value == "DELETED", $"deleting the real backup reported {Py.Repr(gone.BackupStatus)}");
        got = await Refusal(() => ddb.DescribeBackupAsync(new DescribeBackupRequest { BackupArn = backupArn }));
        want = ("BackupNotFoundException", $"Backup not found: {backupArn}");
        Ensure(got == want, $"describing the deleted backup gave {Py.Repr(got)}, expected {Py.Repr(want)}");
    }
}
