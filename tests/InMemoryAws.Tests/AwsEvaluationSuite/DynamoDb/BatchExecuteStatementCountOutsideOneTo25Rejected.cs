// Translated from behavioral/dynamodb/check_batch_execute_statement_count_outside_one_to_25_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-execute-statement-count-outside-one-to-25-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchExecuteStatementCountOutsideOneTo25Rejected
{
    private const string Check = "batch-execute-statement-count-outside-one-to-25-rejected";

    /// <summary>
    /// A PartiQL batch of 26 statements or of none is refused and writes nothing, while a batch
    /// of exactly 25 inserts writes all 25 items.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-execute-statement-count-outside-one-to-25-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqlbatch-");

        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 100));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var over = await Refusal(
            () => ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest { Statements = Inserts(table, 26, "over") }),
            answer => $"the batch was expected to be refused but was accepted: {answer}");
        var overMessage = over.Message ?? "";
        Ensure(
            (over.Code, Masked(overMessage)) == (
                "ValidationException",
                "1 validation error detected: Value '<request>' at 'statements' failed to satisfy " +
                "constraint: Member must have length less than or equal to 25"),
            $"a 26-statement batch gave {Py.Repr(over.Code)} {Py.Repr(overMessage[..Math.Min(300, overMessage.Length)])}");
        Ensure((await StoredKeys(ddb, table)).Count == 0, "the refused 26-statement batch wrote items");

        // Config(parameter_validation=False): the .NET SDK doesn't validate client-side.
        var empty = await Refusal(
            () => ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest { Statements = [] }),
            answer => $"the batch was expected to be refused but was accepted: {answer}");
        Ensure(
            empty.CodeAndMessage() == (
                "ValidationException",
                "1 validation error detected: Value '[]' at 'statements' failed to satisfy constraint: " +
                "Member must have length greater than or equal to 1"),
            $"an empty batch gave {Py.Repr(empty.CodeAndMessage())}");

        var answer = await ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest { Statements = Inserts(table, 25, "fit") });
        var responses = answer.Responses;
        Ensure(responses.Count == 25, $"25 statements produced {responses.Count} responses");
        var failed = responses.Where(r => r.Error is not null).Select(r => r.Error).ToList();
        Ensure(failed.Count == 0, $"statements in the 25-statement batch failed: {Py.Repr(failed)}");

        var want = Enumerable.Range(0, 25).Select(n => $"fit-{n:00}").ToHashSet(StringComparer.Ordinal);
        var got = await StoredKeys(ddb, table);
        Ensure(
            got.SetEquals(want),
            $"after the 25-statement batch the table holds {got.Count} items; " +
            $"missing {Py.Repr(Sorted(want.Except(got)))}, unexpected {Py.Repr(Sorted(got.Except(want)))}");
    }

    /// <summary>The message with the echoed request list, whose rendering varies, replaced by a marker.</summary>
    private static string Masked(string message) =>
        Regex.Replace(message, "^(1 validation error detected: Value ').*(' at 'statements')", "$1<request>$2", RegexOptions.Singleline);

    private static async Task<HashSet<string>> StoredKeys(IAmazonDynamoDB ddb, string table)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, AttributeValue>? start = null;
        do
        {
            var page = await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true, ExclusiveStartKey = start });
            keys.UnionWith(page.Items.Select(item => item["sku"].S));
            start = page.LastEvaluatedKey is { Count: > 0 } next ? next : null;
        }
        while (start is not null);

        return keys;
    }

    private static List<BatchStatementRequest> Inserts(string table, int count, string label) =>
    [
        .. Enumerable.Range(0, count).Select(n => new BatchStatementRequest
        {
            Statement = $"INSERT INTO \"{table}\" VALUE {{'sku': ?}}",
            Parameters = [S($"{label}-{n:00}")],
        }),
    ];
}
