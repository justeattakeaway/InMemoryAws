// Translated from behavioral/dynamodb/check_consistent_scan_resumed_after_writes_between_pages_reflects_them_and_not_a_refused_one.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.consistent-scan-resumed-after-writes-between-pages-reflects-them-and-not-a-refused-one</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConsistentScanResumedAfterWritesBetweenPagesReflectsThemAndNotARefusedOne
{
    private const string Check = "consistent-scan-resumed-after-writes-between-pages-reflects-them-and-not-a-refused-one";
    private const int Page = 3;
    private const string ConditionFailedMessage = "The conditional request failed";
    private static readonly List<string> Keys = [.. Enumerable.Range(0, 8).Select(n => "row-" + n.ToString("00", CultureInfo.InvariantCulture))];

    /// <summary>
    /// Each page of a strongly consistent Scan reflects writes completed before that page's request:
    /// after page one, an update and a delete of unread items show on the resumed pages, while a
    /// refused conditional update of another unread item leaves it unchanged until a true one lands.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.consistent-scan-resumed-after-writes-between-pages-reflects-them-and-not-a-refused-one")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-midscan-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(table, 240.0, status => $"table status was {Py.Repr(status)} after 240s, not ACTIVE");

        foreach (var pk in Keys)
        {
            await ddb.PutItemAsync(table, Item(("pk", S(pk)), ("n", N("1"))));
        }

        var first = await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true, Limit = Page });
        var firstKeys = first.Items.Select(item => item["pk"].S).ToList();
        Ensure(firstKeys.Count == Page, $"first page held {firstKeys.Count} items, expected {Page}");
        var cursor = first.LastEvaluatedKey is { Count: > 0 } lek ? lek : null;
        Ensure(
            Py.Equal(cursor, Item(("pk", S(firstKeys[^1])))),
            $"first page cursor was {Py.Repr(cursor)}, expected the key of its last item {Py.Repr(firstKeys[^1])}");
        var unread = Sorted(Keys.Except(firstKeys));
        var (bumped, removed, guarded) = (unread[0], unread[1], unread[2]);
        var alreadyRead = firstKeys[0];

        // Between the pages: two writes that complete, one on an item already returned.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S(bumped))),
            UpdateExpression = "SET n = :to",
            ConditionExpression = "n = :from",
            ExpressionAttributeValues = Item((":to", N("7")), (":from", N("1"))),
        });
        await ddb.DeleteItemAsync(table, Item(("pk", S(removed))));
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S(alreadyRead))),
            UpdateExpression = "SET n = :to",
            ExpressionAttributeValues = Item((":to", N("50"))),
        });

        // And one refused: the condition names a value the item does not hold.
        Task<UpdateItemResponse> GuardedUpdate() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S(guarded))),
            UpdateExpression = "SET n = :to",
            ConditionExpression = "n = :from",
            ExpressionAttributeValues = Item((":to", N("99")), (":from", N("2"))),
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
        });

        var err = await Refusal(GuardedUpdate, answer => $"the write was expected to be refused, but it returned {answer}");
        var got = err.CodeAndMessage();
        Ensure(got == ("ConditionalCheckFailedException", ConditionFailedMessage), $"refused update answered {Py.Repr(got)}");
        Ensure(
            Py.Equal(err.OldItem(), Item(("pk", S(guarded)), ("n", N("1")))),
            $"ALL_OLD of the refused update was {Py.Repr(err.OldItem())}, expected n=1");

        var (sizes, rest) = await RestOfScan(ddb, table, cursor!);
        Ensure(sizes.All(size => size <= Page), $"a resumed page exceeded Limit {Page}: {Py.Repr(sizes)}");
        var expected = unread.Where(pk => pk != removed).ToDictionary(pk => pk, _ => "1", StringComparer.Ordinal);
        expected[bumped] = "7";
        Ensure(
            Py.Equal(rest, expected),
            $"resumed consistent scan returned {Py.Repr(rest)}; expected {Py.Repr(expected)} " +
            $"({Py.Repr(bumped)} raised to 7, {Py.Repr(removed)} gone, {Py.Repr(guarded)} still 1, no first-page item)");

        // Make the condition true, then the identical refused update goes through.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S(guarded))),
            UpdateExpression = "SET n = :two",
            ExpressionAttributeValues = Item((":two", N("2"))),
        });
        await GuardedUpdate();
        var after = await ddb.ConsistentItem(table, Item(("pk", S(guarded))));
        Ensure(
            Py.Equal(after, Item(("pk", S(guarded)), ("n", N("99")))),
            $"after the condition held, {Py.Repr(guarded)} read back {Py.Repr(after)}, expected n=99");

        var whole = new Dictionary<string, string>(StringComparer.Ordinal);
        var request = new ScanRequest { TableName = table, ConsistentRead = true };
        var reachedEnd = false;
        for (var i = 0; i < 10; i++)
        {
            var page = await ddb.ScanAsync(request);
            foreach (var item in page.Items)
            {
                whole[item["pk"].S] = item["n"].N;
            }

            if (page.LastEvaluatedKey is not { Count: > 0 })
            {
                reachedEnd = true;
                break;
            }

            request.ExclusiveStartKey = page.LastEvaluatedKey;
        }

        Ensure(reachedEnd, "the full consistent scan never reached its last page");
        var final = Keys.Where(pk => pk != removed).ToDictionary(pk => pk, _ => "1", StringComparer.Ordinal);
        final[bumped] = "7";
        final[guarded] = "99";
        final[alreadyRead] = "50";
        Ensure(Py.Equal(whole, final), $"full consistent scan returned {Py.Repr(whole)}, expected {Py.Repr(final)}");
    }

    /// <summary>Resume a strongly consistent Scan from <paramref name="cursor"/> to its end: page sizes and pk -> n.</summary>
    private static async Task<(List<int> Sizes, Dictionary<string, string> Found)> RestOfScan(
        IAmazonDynamoDB ddb, string name, Dictionary<string, AttributeValue> cursor)
    {
        var sizes = new List<int>();
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        var request = new ScanRequest { TableName = name, ConsistentRead = true, Limit = Page, ExclusiveStartKey = cursor };
        for (var i = 0; i < 10; i++)
        {
            var page = await ddb.ScanAsync(request);
            sizes.Add(page.Items.Count);
            foreach (var item in page.Items)
            {
                var pk = item["pk"].S;
                Ensure(!found.ContainsKey(pk), $"{Py.Repr(pk)} was returned twice by the resumed scan; pages {Py.Repr(sizes)}");
                found[pk] = item["n"].N;
            }

            if (page.LastEvaluatedKey is not { Count: > 0 } next)
            {
                return (sizes, found);
            }

            request.ExclusiveStartKey = next;
        }

        throw Fail($"the resumed scan still returned a LastEvaluatedKey after pages {Py.Repr(sizes)}");
    }
}
