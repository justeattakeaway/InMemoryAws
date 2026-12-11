// Translated from behavioral/dynamodb/check_partiql_select_scan_pages_at_1mb_and_next_token_resumes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-select-scan-pages-at-1mb-and-next-token-resumes</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlSelectScanPagesAt1mbAndNextTokenResumes
{
    private const string Check = "partiql-select-scan-pages-at-1mb-and-next-token-resumes";
    private const int BlobBytes = 380_000;
    private const int Rows = 4;

    // Equal items of ~380 KB: two read 760 KB, under 1 MB, and the third crosses it, so a page ends
    // with the third item read.
    private const int FirstPage = 3;

    /// <summary>
    /// A PartiQL SELECT over equal ~380 KB items ends its first page with the item whose read
    /// crosses 1 MB, even when it projects only the key, and its NextToken resumes so that every item
    /// is read exactly once; a WHERE that matches nothing still pages, filtering after the read.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-select-scan-pages-at-1mb-and-next-token-resumes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqpage-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => Drop(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var keys = Enumerable.Range(0, Rows).Select(n => $"row-{n}").ToHashSet();
        foreach (var key in Sorted(keys))
        {
            await ddb.PutItemAsync(table, Item(("pk", S(key)), ("payload", S(new string(key[^1], BlobBytes)))));
        }

        // Four items of 380,000 bytes are about 1.5 MB, so no single 1 MB read can hold them all.
        var keyed = await Pages(ddb, $"SELECT pk FROM \"{table}\"");
        var first = keyed[0].Items;
        Ensure(
            !string.IsNullOrEmpty(keyed[0].NextToken),
            $"a key-only SELECT over ~1.5 MB returned {first.Count} items and no NextToken");
        var counts = keyed.Select(page => page.Items.Count).ToList();
        Ensure(
            counts.SequenceEqual([FirstPage, Rows - FirstPage]),
            $"a key-only SELECT paged {Py.Repr(counts)} items, expected " +
            $"{Py.Repr(new[] { FirstPage, Rows - FirstPage })}: the first page ends at the item crossing 1 MB");
        Ensure(
            keyed.SelectMany(page => page.Items).All(item => item.Keys.SequenceEqual(["pk"])),
            "the key-only SELECT returned attributes beyond pk");
        var seen = keyed.SelectMany(page => page.Items).Select(item => item["pk"].S).ToList();
        Ensure(
            Sorted(seen).SequenceEqual(Sorted(keys)),
            $"following NextToken read keys {Py.Repr(Sorted(seen))}, expected each of {Py.Repr(Sorted(keys))} once");
        Ensure(keyed[^1].NextToken is null, "the final page of the SELECT still carried a NextToken");

        var filtered = await Pages(ddb, $"SELECT pk FROM \"{table}\" WHERE payload = 'never-stored'");
        Ensure(
            filtered[0].Items.Count == 0 && !string.IsNullOrEmpty(filtered[0].NextToken),
            $"a never-matching WHERE gave a first page of {filtered[0].Items.Count} items and " +
            $"NextToken present={(string.IsNullOrEmpty(filtered[0].NextToken) ? "False" : "True")}, expected an empty page that pages on");
        var matched = filtered.SelectMany(page => page.Items).ToList();
        Ensure(matched.Count == 0, $"a never-matching WHERE returned {Py.Repr(matched)}");

        var hit = await Pages(ddb, $"SELECT pk FROM \"{table}\" WHERE payload = ?", [S(new string('2', BlobBytes))]);
        var hits = hit.SelectMany(page => page.Items).Select(item => item["pk"].S).ToList();
        Ensure(hits.SequenceEqual(["row-2"]), $"a WHERE matching one stored blob returned keys {Py.Repr(hits)}");
    }

    /// <summary>Every response of a SELECT, following NextToken until the read is complete.</summary>
    private static async Task<List<ExecuteStatementResponse>> Pages(IAmazonDynamoDB ddb, string statement, List<AttributeValue>? parameters = null)
    {
        var pages = new List<ExecuteStatementResponse>();
        string? token = null;
        for (var i = 0; i < Rows + 3; i++)
        {
            var request = new ExecuteStatementRequest { Statement = statement, ConsistentRead = true };
            if (parameters is { Count: > 0 })
            {
                request.Parameters = parameters;
            }

            if (!string.IsNullOrEmpty(token))
            {
                request.NextToken = token;
            }

            var page = await ddb.ExecuteStatementAsync(request);
            page.Items ??= [];
            pages.Add(page);
            token = page.NextToken;
            if (string.IsNullOrEmpty(token))
            {
                return pages;
            }
        }

        throw Fail($"the SELECT still returned a NextToken after {pages.Count} pages");
    }

    /// <summary>Delete the table once it can be deleted; an absent table is already gone.</summary>
    private static async Task Drop(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            var status = (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
            if (status == "CREATING")
            {
                await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 25);
            }

            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }
    }
}
