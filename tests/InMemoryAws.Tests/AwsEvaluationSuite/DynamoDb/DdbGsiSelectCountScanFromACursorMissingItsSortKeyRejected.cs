// Translated from behavioral/dynamodb/check_ddb_gsi_select_count_scan_from_a_cursor_missing_its_sort_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-select-count-scan-from-a-cursor-missing-its-sort-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiSelectCountScanFromACursorMissingItsSortKeyRejected
{
    private const string Check = "ddb-gsi-select-count-scan-from-a-cursor-missing-its-sort-key-rejected";

    private const string TruncatedExpected = "The provided starting key is invalid";

    /// <summary>
    /// A Select=COUNT scan resumed from a cursor stripped of its TaskId sort key is refused, while the full composite cursor resumes the count.
    /// On a composite-key table the starting key must name both key attributes; a target that guesses the missing half miscounts.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-select-count-scan-from-a-cursor-missing-its-sort-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-cntkey-");
        await Seed(ctx, name);
        const int limit = 7;

        var first = await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.COUNT, Limit = limit, ConsistentRead = true });
        var cursor = first.LastEvaluatedKey;
        var cursorKeys = cursor.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(
            first.Count == limit && cursorKeys.SequenceEqual(["ContentId", "TaskId"]),
            $"a Limit={limit} COUNT page reported Count {Py.Repr(first.Count)} and cursor keys " +
            $"{Py.Repr(cursorKeys)}, expected {limit} and both key attributes");

        async Task<(int Count, int Scanned)> Resume(Dictionary<string, AttributeValue>? start)
        {
            var (count, scanned) = (0, 0);
            while (start is { Count: > 0 })
            {
                var page = await ddb.ScanAsync(new ScanRequest
                {
                    TableName = name,
                    Select = Select.COUNT,
                    ConsistentRead = true,
                    ExclusiveStartKey = start,
                });
                count += page.Count ?? 0;
                scanned += page.ScannedCount ?? 0;
                start = page.LastEvaluatedKey;
            }

            return (count, scanned);
        }

        var remainder = Records.Count - limit;
        var resumed = await Resume(cursor);
        Ensure(
            resumed == (remainder, remainder),
            $"the COUNT walk from the full cursor reported ({resumed.Count}, {resumed.Scanned}), expected " +
            $"({remainder}, {remainder})");

        var truncated = Item(("ContentId", cursor["ContentId"]));
        var got = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            Select = Select.COUNT,
            ConsistentRead = true,
            ExclusiveStartKey = truncated,
        }));
        Ensure(
            got == ("ValidationException", TruncatedExpected),
            $"a COUNT scan from a cursor without TaskId answered {ErrorRepr(got)}, expected " +
            $"{ErrorRepr(("ValidationException", TruncatedExpected))}");

        var again = await Resume(cursor);
        Ensure(
            again == (remainder, remainder),
            $"after the refused call the full cursor counts ({again.Count}, {again.Scanned}), expected ({remainder}, {remainder})");
    }
}
