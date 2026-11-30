// Translated from behavioral/dynamodb/check_delete_table_arn_over_1024_chars_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-table-arn-over-1024-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteTableArnOver1024CharsRejected
{
    private const string Check = "delete-table-arn-over-1024-chars-rejected";
    private const int MaxTableArg = 1024;
    private const string ValueHead = "1 validation error detected: Value '";

    /// <summary>A table ARN under <paramref name="prefix"/> whose table segment pads it to exactly <paramref name="length"/> characters.</summary>
    private static string PaddedArn(string prefix, int length)
    {
        var arn = prefix + new string('t', length - prefix.Length);
        Ensure(arn.Length == length, $"built an ARN of {arn.Length} characters, wanted {length}");
        return arn;
    }

    private static string Tail(string? message, int count) =>
        message is null ? string.Empty : message[Math.Max(0, message.Length - count)..];

    /// <summary>
    /// DeleteTable's TableName takes at most 1024 characters: a 1025-character ARN fails that bound,
    /// a 1024-character one passes it and fails the 255-character table-name rule, and a real ARN deletes.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-table-arn-over-1024-chars-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-delarn-");
        var created = await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 90));
        var tableArn = created.TableDescription.TableArn;
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        Task<(string? Code, string? Message)> Refusal(string name) =>
            DynamoDbTableChecks.RefusalOf(() => ddb.DeleteTableAsync(name), answer => $"the delete was accepted: {answer}");

        var prefix = $"arn:aws:dynamodb:{ctx.Region}:{ctx.Account}:table/";
        var over = PaddedArn(prefix, MaxTableArg + 1);
        var (code, message) = await Refusal(over);
        Ensure(code == "ValidationException", $"a 1025-character TableName gave {Py.Repr(code)}");
        Ensure(message?.StartsWith(ValueHead, StringComparison.Ordinal) == true, $"a 1025-character TableName gave {Py.Repr(message?[..Math.Min(80, message.Length)])}");
        Ensure(message!.EndsWith(
            "' at 'tableName' failed to satisfy constraint:"
            + $" Member must have length less than or equal to {MaxTableArg}", StringComparison.Ordinal),
            $"a 1025-character TableName gave the message ending {Py.Repr(Tail(message, 160))}");

        var atLimit = PaddedArn(prefix, MaxTableArg);
        (code, message) = await Refusal(atLimit);
        Ensure(code == "ValidationException", $"a 1024-character TableName gave {Py.Repr(code)}");
        Ensure(message?.StartsWith(ValueHead, StringComparison.Ordinal) == true, $"a 1024-character TableName gave {Py.Repr(message?[..Math.Min(80, message.Length)])}");
        Ensure(message!.EndsWith(
            "' at 'tableName' failed to satisfy constraint:"
            + " Table name of ARN must have length less than or equal to 255", StringComparison.Ordinal),
            $"a 1024-character TableName gave the message ending {Py.Repr(Tail(message, 160))}");

        var status = (await ddb.DescribeTableAsync(table)).Table.TableStatus?.Value;
        Ensure(status == "ACTIVE", $"after two refused deletes the table is {Py.Repr(status)}, not ACTIVE");
        var gone = (await ddb.DeleteTableAsync(tableArn)).TableDescription;
        Ensure(gone.TableName == table, $"deleting by ARN described table {Py.Repr(gone.TableName)}");
        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 90);
        (code, message) = await ddb.DescribeTableRefusal(table);
        Ensure(code == "ResourceNotFoundException", $"reading the deleted table gave {Py.Repr(code)}");
        Ensure(message?.StartsWith("Requested resource not found: Table: ", StringComparison.Ordinal) == true,
            $"reading the deleted table gave the message {Py.Repr(message)}");
        Ensure(message!.EndsWith(" not found", StringComparison.Ordinal), $"reading the deleted table gave {Py.Repr(message)}");
    }
}
