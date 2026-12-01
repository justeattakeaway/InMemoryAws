// Translated from behavioral/dynamodb/check_consistent_scan_pages_hold_writes_just_made_and_omit_a_refused_conditional_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.consistent-scan-pages-hold-writes-just-made-and-omit-a-refused-conditional-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConsistentScanPagesHoldWritesJustMadeAndOmitARefusedConditionalWrite
{
    private const string Check = "consistent-scan-pages-hold-writes-just-made-and-omit-a-refused-conditional-write";
    private const string Refused = "The conditional request failed";

    /// <summary>
    /// A strongly consistent Scan, read page by page, holds every write completed just before it
    /// (update, delete, put) and none of the two conditional writes DynamoDB refused.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Scan.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.consistent-scan-pages-hold-writes-just-made-and-omit-a-refused-conditional-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-strongscan-");

        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await AwaitActive(ddb, table, BudgetSeconds(ctx, 240.0, 60), 240.0);

        foreach (var label in new[] { "apple", "birch", "cedar", "dune", "ember" })
        {
            await ddb.PutItemAsync(table, Item(("pk", S(label)), ("qty", N("10"))));
        }

        // Writes that complete: one update, one delete and one new item, each behind a true condition.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("apple"))),
            UpdateExpression = "SET qty = qty + :step",
            ConditionExpression = "qty = :was",
            ExpressionAttributeValues = Item((":step", N("5")), (":was", N("10"))),
        });
        await ddb.DeleteItemAsync(new DeleteItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("birch"))),
            ConditionExpression = "attribute_exists(pk)",
        });
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = Item(("pk", S("fjord")), ("qty", N("3"))),
            ConditionExpression = "attribute_not_exists(pk)",
        });

        // Writes that are refused: an update whose condition names a value the item does not hold,
        // and a put that requires an item which was never written.
        var badUpdate = await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = Item(("pk", S("cedar"))),
                UpdateExpression = "SET qty = :big",
                ConditionExpression = "qty = :guess",
                ExpressionAttributeValues = Item((":big", N("999")), (":guess", N("11"))),
                ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            }),
            answer => $"the conditional write was expected to be refused, yet it returned {answer}");
        Ensure(badUpdate.Code == "ConditionalCheckFailedException", $"refused update answered {Py.Repr(badUpdate.Code)}");
        Ensure(badUpdate.Message == Refused, $"refused update message was {Py.Repr(badUpdate.Message)}, expected {Py.Repr(Refused)}");
        var old = badUpdate.OldItem();
        Ensure(
            Py.Equal(old, Item(("pk", S("cedar")), ("qty", N("10")))),
            $"ALL_OLD on the refused update returned {Py.Repr(old)}, expected cedar with qty 10");

        var badPut = await Refusal(
            () => ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = Item(("pk", S("ghost")), ("qty", N("1"))),
                ConditionExpression = "attribute_exists(pk)",
            }),
            answer => $"the conditional write was expected to be refused, yet it returned {answer}");
        Ensure(badPut.Code == "ConditionalCheckFailedException", $"refused put answered {Py.Repr(badPut.Code)}");
        Ensure(badPut.Message == Refused, $"refused put message was {Py.Repr(badPut.Message)}, expected {Py.Repr(Refused)}");

        var (sizes, seen) = await StrongScanByPages(ddb, table);
        Ensure(sizes.All(n => n <= 2), $"a page held more items than Limit=2: {Py.Repr(sizes)}");
        var want = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["apple"] = "15", ["cedar"] = "10", ["dune"] = "10", ["ember"] = "10", ["fjord"] = "3",
        };
        Ensure(
            Py.Equal(seen, want),
            $"strongly consistent scan returned {Py.Repr(seen)}; expected apple raised to 15, birch gone, " +
            "fjord present, cedar untouched and no ghost item");
        Ensure(sizes.Sum() == 5, $"pages {Py.Repr(sizes)} do not add up to the 5 live items");
    }

    /// <summary>A wait's timeout: <paramref name="capS"/> cut to the time left less <paramref name="reserveS"/>, at least half of it.</summary>
    private static double BudgetSeconds(FidelityContext ctx, double capS, double reserveS)
    {
        var left = ctx.TimeLeftSeconds;
        return Math.Max(1.0, Math.Min(capS, Math.Max(left - reserveS, left / 2)));
    }

    private static async Task AwaitActive(IAmazonDynamoDB ddb, string name, double budgetS, double capS)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetS);
        while (true)
        {
            var status = (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
            if (status == "ACTIVE")
            {
                return;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                if (budgetS < capS)
                {
                    throw new TimeoutException($"table stayed {Py.Repr(status)}: the run budget ended first; not graded");
                }

                throw Fail($"table stayed {Py.Repr(status)} past {budgetS:0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Every page of a strongly consistent Scan at Limit=2: page sizes and the pk -> qty map.</summary>
    private static async Task<(List<int> Sizes, Dictionary<string, string> Seen)> StrongScanByPages(IAmazonDynamoDB ddb, string name)
    {
        var sizes = new List<int>();
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        var request = new ScanRequest { TableName = name, ConsistentRead = true, Limit = 2 };
        for (var i = 0; i < 12; i++)
        {
            var page = await ddb.ScanAsync(request);
            sizes.Add(page.Items.Count);
            foreach (var item in page.Items)
            {
                var key = item["pk"].S;
                Ensure(!seen.ContainsKey(key), $"key {Py.Repr(key)} came back on two pages; page sizes so far {Py.Repr(sizes)}");
                seen[key] = item["qty"].N;
            }

            if (page.LastEvaluatedKey is not { Count: > 0 } cursor)
            {
                return (sizes, seen);
            }

            request.ExclusiveStartKey = cursor;
        }

        throw Fail($"the scan was still issuing a LastEvaluatedKey after pages {Py.Repr(sizes)}");
    }
}
