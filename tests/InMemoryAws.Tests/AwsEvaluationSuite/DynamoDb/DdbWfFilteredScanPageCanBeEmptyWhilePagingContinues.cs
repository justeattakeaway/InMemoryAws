// Translated from behavioral/dynamodb/check_ddb_wf_filtered_scan_page_can_be_empty_while_paging_continues.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-filtered-scan-page-can-be-empty-while-paging-continues</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfFilteredScanPageCanBeEmptyWhilePagingContinues
{
    private const string Check = "ddb-wf-filtered-scan-page-can-be-empty-while-paging-continues";

    /// <summary>
    /// Scan Limit bounds items examined, not returned: a filtered page can be empty with a token.
    /// Following LastEvaluatedKey to exhaustion must still collect every matching item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-filtered-scan-page-can-be-empty-while-paging-continues")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-page-");

        var pages = new List<(int Count, int Scanned, bool Token)>();
        var collected = new List<Dictionary<string, AttributeValue>>();
        var emptyPagesWithToken = 0;
        string PagesRepr() => "[" + string.Join(", ", pages.Select(p => $"({p.Count}, {p.Scanned}, {(p.Token ? "True" : "False")})")) + "]";
        Dictionary<string, AttributeValue>? start = null;
        while (true)
        {
            var page = await ddb.ScanAsync(new ScanRequest
            {
                TableName = name,
                Limit = 1,
                ConsistentRead = true,
                FilterExpression = "#s = :want",
                ExpressionAttributeNames = Names(("#s", "status")),
                ExpressionAttributeValues = Item((":want", S("processing"))),
                ExclusiveStartKey = start,
            });
            var hasToken = page.LastEvaluatedKey is { Count: > 0 };
            pages.Add((page.Count ?? 0, page.ScannedCount ?? 0, hasToken));
            collected.AddRange(page.Items ?? []);
            Ensure(
                page.ScannedCount <= 1,
                $"page {pages.Count} examined {page.ScannedCount} items under Limit=1; Limit bounds " +
                "the items EXAMINED");
            if (page.Count == 0 && hasToken)
            {
                emptyPagesWithToken += 1;
            }

            start = page.LastEvaluatedKey;
            if (!hasToken)
            {
                break;
            }

            Ensure(
                pages.Count <= Rows.Count + 2,
                $"paging did not terminate within {Rows.Count + 2} pages: {PagesRepr()}");
        }

        // On real AWS the page that consumed the last item still carries a
        // LastEvaluatedKey and a further empty page ends the walk; Scan only documents that an
        // absent LastEvaluatedKey ends it, so ending on the last item's page is accepted too.
        Ensure(
            pages.Count == Rows.Count + 1 || pages.Count == Rows.Count,
            $"a Limit=1 walk of a {Rows.Count}-item table took {pages.Count} pages ({PagesRepr()}); " +
            "one page per item EXAMINED, plus at most one empty terminating page");
        var final = pages[^1];
        Ensure(
            final == (0, 0, false) || (pages.Count == Rows.Count && (final.Scanned, final.Token) == (1, false)),
            $"the terminating page is ({final.Count}, {final.Scanned}, {(final.Token ? "True" : "False")}), expected (0, 0, False) or the last item's page " +
            "without a token");
        Ensure(
            pages.Take(pages.Count - 1).All(p => p.Scanned == 1 && p.Token),
            "every page before the terminator must have examined exactly one item and carried a " +
            $"token; the walk was {PagesRepr()}");
        Ensure(
            emptyPagesWithToken >= 1,
            $"no page came back empty with a LastEvaluatedKey ({PagesRepr()}); with one matching item in " +
            $"{Rows.Count} and Limit=1, at least one page must be empty and still continue");
        List<string> matching = [.. Rows.Where(r => r.Status == "processing").Select(r => r.Id).Order(StringComparer.Ordinal)];
        Ensure(
            Ids(collected).SequenceEqual(matching),
            $"the paged walk collected {Py.Repr(Ids(collected))}, expected " +
            $"{Py.Repr(matching)} -- following the token to exhaustion must lose nothing");
        Ensure(!final.Token, $"the final page still carried a LastEvaluatedKey ({PagesRepr()}); exhaustion must drop it");
    }
}
