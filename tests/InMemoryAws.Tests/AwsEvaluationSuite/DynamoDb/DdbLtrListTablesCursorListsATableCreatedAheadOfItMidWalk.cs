// Translated from behavioral/dynamodb/check_ddb_ltr_list_tables_cursor_lists_a_table_created_ahead_of_it_mid_walk.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-list-tables-cursor-lists-a-table-created-ahead-of-it-mid-walk</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrListTablesCursorListsATableCreatedAheadOfItMidWalk
{
    private const string Check = "ddb-ltr-list-tables-cursor-lists-a-table-created-ahead-of-it-mid-walk";

    /// <summary>
    /// A Limit=1 ListTables walk resumed after two tables are created mid-walk lists the one named after its cursor and not the one named before it.
    /// LastEvaluatedTableName is a position in name order, not a snapshot, so an inventory paging through a changing region sees new tables ahead of it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-list-tables-cursor-lists-a-table-created-ahead-of-it-mid-walk")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var tok = FidelityContext.UniqueName("sim2real-ddb-ltr-live-");
        var (behind, cursor, ahead, last) = ($"{tok}-a", $"{tok}-b", $"{tok}-c", $"{tok}-d");
        foreach (var n in new[] { cursor, last })
        {
            await Create(ctx, ddb, Check, n);
        }

        foreach (var n in new[] { cursor, last })
        {
            await Active(ddb, n);
        }

        var page = await ddb.ListTablesAsync(new ListTablesRequest { Limit = 1, ExclusiveStartTableName = tok });
        Ensure(
            page.TableNames.SequenceEqual([cursor]) && page.LastEvaluatedTableName == cursor,
            $"the first Limit=1 page from {Py.Repr(tok)} is {Py.Repr(new Dictionary<string, object?> { ["TableNames"] = page.TableNames, ["LastEvaluatedTableName"] = page.LastEvaluatedTableName })}, " +
            $"expected [{Py.Repr(cursor)}] with that name as its cursor");

        foreach (var n in new[] { behind, ahead })
        {
            await Create(ctx, ddb, Check, n);
        }

        foreach (var n in new[] { behind, ahead })
        {
            await Active(ddb, n);
        }

        List<string> everything = [.. new[] { behind, cursor, ahead, last }.Order(StringComparer.Ordinal)];
        await Poll(
            () => ListedUnder(ddb, tok, exclusiveStart: tok),
            names => names.SequenceEqual(everything),
            description: $"ListTables from {Py.Repr(tok)} lists all four tables");

        var walked = new List<string>();
        var start = page.LastEvaluatedTableName;
        for (var i = 0; i < 10; i++)
        {
            var nxt = await ddb.ListTablesAsync(new ListTablesRequest { Limit = 1, ExclusiveStartTableName = start });
            var mine = (nxt.TableNames ?? []).Where(n => n.StartsWith(tok, StringComparison.Ordinal)).ToList();
            if (mine.Count == 0)
            {
                break;
            }

            walked.AddRange(mine);
            start = nxt.LastEvaluatedTableName;
            if (string.IsNullOrEmpty(start))
            {
                break;
            }
        }

        Ensure(
            walked.SequenceEqual([ahead, last]),
            $"resuming from {Py.Repr(cursor)} listed {Py.Repr(walked)}, expected [{Py.Repr(ahead)}, {Py.Repr(last)}]: the table created " +
            $"ahead of the cursor is listed and the one behind it, {Py.Repr(behind)}, is not");
    }
}
