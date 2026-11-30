// Translated from behavioral/dynamodb/check_list_tables_exclusive_start_name_length_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.list-tables-exclusive-start-name-length-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListTablesExclusiveStartNameLengthBoundsRejected
{
    private const string Check = "list-tables-exclusive-start-name-length-bounds-rejected";

    // The SDK's analyzers refuse a literal under-length name.
    private static readonly string UnderLength = "si";

    private static async Task<(string? Code, string? Message)> Refusal(Func<Task<ListTablesResponse>> call)
    {
        var (answer, error) = await FidelityContext.Capture(call);
        return error is null
            ? throw Fail($"ListTables was accepted but must be refused; it listed {answer?.TableNames?.Count ?? 0} names")
            : (error.Code, error.Message);
    }

    /// <summary>Walk ListTables from <paramref name="start"/> until <paramref name="wanted"/> appears or the names sort past it.</summary>
    private static async Task<bool> Reaches(IAmazonDynamoDB ddb, string start, string wanted)
    {
        var cursor = start;
        for (var i = 0; i < 25; i++)
        {
            var page = await ddb.ListTablesAsync(new ListTablesRequest { ExclusiveStartTableName = cursor, Limit = 100 });
            var names = page.TableNames ?? [];
            Ensure(names.All(n => string.CompareOrdinal(n, start) > 0), $"a page resumed at or before {Py.Repr(start)}: {Py.Repr(names.Take(3).ToList())}");
            if (names.Contains(wanted))
            {
                return true;
            }

            if (names.Any(n => string.CompareOrdinal(n, wanted) > 0) || string.IsNullOrEmpty(page.LastEvaluatedTableName))
            {
                return false;
            }

            cursor = page.LastEvaluatedTableName;
        }

        throw Fail($"ListTables from {Py.Repr(start)} did not reach or pass {Py.Repr(wanted)} in 25 pages");
    }

    /// <summary>
    /// ListTables resumes after an ExclusiveStartTableName of 3 or 255 characters, which need not name
    /// a table; a 2- or 256-character start name is refused as a length violation.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.list-tables-exclusive-start-name-length-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // The service, not the SDK, must judge the under-length start name.
        var raw = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-ltstart-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("pk", ScalarAttributeType.S)],
            KeySchema = [new("pk", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 150));
        // A table still being created refuses DeleteTable, so the teardown needs it ACTIVE first.
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        Ensure(string.CompareOrdinal(table[^1..], "-") > 0, $"the table name must end above '-' to build a cursor before it: {Py.Repr(table)}");
        // A 255-character name that sorts immediately before the table: its prefix, then '-' padding.
        var longest = (table[..^1] + new string('-', 255))[..255];
        Ensure(longest.Length == 255 && string.CompareOrdinal(longest, table) < 0, $"cursor of {longest.Length} chars does not precede the table");

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(60);
        while (true)
        {
            var first = (await ddb.ListTablesAsync(new ListTablesRequest { ExclusiveStartTableName = longest, Limit = 1 })).TableNames ?? [];
            if (first.SequenceEqual([table]))
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"a 255-character start name before the table listed {Py.Repr(first)}, not [{Py.Repr(table)}]");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(await Reaches(ddb, "sim", table), $"ListTables from the 3-character start 'sim' never listed {Py.Repr(table)}");

        var shortResult = await Refusal(() => raw.ListTablesAsync(new ListTablesRequest { ExclusiveStartTableName = UnderLength }));
        (string?, string?) wantShort = (
            "ValidationException",
            "1 validation error detected: Value 'si' at 'exclusiveStartTableName' failed to satisfy "
            + "constraint: Member must have length greater than or equal to 3");
        Ensure(shortResult == wantShort, $"a 2-character start name gave {Py.Repr(shortResult)}, expected {Py.Repr(wantShort)}");

        var tooLong = longest + "-";
        var over = await Refusal(() => ddb.ListTablesAsync(new ListTablesRequest { ExclusiveStartTableName = tooLong }));
        (string?, string?) wantOver = (
            "ValidationException",
            $"1 validation error detected: Value '{tooLong}' at 'exclusiveStartTableName' failed to "
            + "satisfy constraint: Member must have length less than or equal to 255");
        Ensure(over == wantOver,
            $"a 256-character start name gave code {Py.Repr(over.Code)} and a {over.Message?.Length ?? 0}-character message; "
            + $"expected {Py.Repr(wantOver.Item1)} with the 255 length constraint");
    }
}
