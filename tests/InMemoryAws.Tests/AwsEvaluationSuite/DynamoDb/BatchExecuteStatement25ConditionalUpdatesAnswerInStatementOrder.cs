// Translated from behavioral/dynamodb/check_batch_execute_statement_25_conditional_updates_answer_in_statement_order.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-execute-statement-25-conditional-updates-answer-in-statement-order</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchExecuteStatement25ConditionalUpdatesAnswerInStatementOrder
{
    private const string Check = "batch-execute-statement-25-conditional-updates-answer-in-statement-order";
    private const int Rows = 25;
    private const int Stride = 7; // coprime with 25, so slot i -> row (7 * i) % 25 visits every row once, out of key order

    private static string Row(int n) => $"row-{n:00}";

    private static int Target(int slot) => Stride * slot % Rows;

    /// <summary>Slots whose condition names a version the row does not hold.</summary>
    private static bool Misses(int slot) => slot % 4 == 1;

    /// <summary>
    /// A full 25-statement PartiQL batch of conditional updates answers one response per statement in
    /// the order sent: each failed condition sits in its own slot with its own item, the rest apply.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-execute-statement-25-conditional-updates-answer-in-statement-order")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bes-order-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        await Seed(ddb, table);

        var statements = Enumerable.Range(0, Rows).Select(slot => new BatchStatementRequest
        {
            Statement = $"UPDATE \"{table}\" SET val = ? WHERE pk = ? AND ver = ?",
            Parameters = [S($"slot-{slot:00}"), S(Row(Target(slot))), N(Misses(slot) ? "9" : "1")],
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
        }).ToList();
        var responses = (await ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest { Statements = statements })).Responses;
        Ensure(responses.Count == Rows, $"{Rows} statements produced {responses.Count} responses");

        for (var slot = 0; slot < responses.Count; slot++)
        {
            var answer = responses[slot];
            var row = Row(Target(slot));
            if (Misses(slot))
            {
                var err = answer.Error;
                Ensure(err is not null, $"slot {slot} ({row}, wrong version) carries no Error: {Py.Repr(Slot(answer))}");
                Ensure(
                    (err.Code?.Value, err.Message) == ("ConditionalCheckFailed", "The conditional request failed"),
                    $"slot {slot} error was {Py.Repr(err.Code)} {Py.Repr(err.Message)}");
                var want = Item(("pk", S(row)), ("ver", N("1")), ("val", S("seed")));
                Ensure(
                    Py.Equal(err.Item, want),
                    $"slot {slot} must return the item its own statement named ({row}); got {Py.Repr(err.Item)}");
            }
            else
            {
                Ensure(answer.Error is null, $"slot {slot} ({row}, matching version) failed: {Py.Repr(Slot(answer))}");
            }
        }

        var expected = Enumerable.Range(0, Rows).ToDictionary(slot => Row(Target(slot)), slot => Misses(slot) ? "seed" : $"slot-{slot:00}");
        var got = await Stored(ddb, table);
        var wrong = expected
            .Where(e => got.GetValueOrDefault(e.Key) != e.Value)
            .ToDictionary(e => e.Key, e => (got.GetValueOrDefault(e.Key), e.Value));
        Ensure(
            wrong.Count == 0 && got.Keys.ToHashSet().SetEquals(expected.Keys),
            $"after the batch {wrong.Count} rows differ (row: (stored, expected)): {Py.Repr(wrong)}; " +
            $"unexpected rows {Py.Repr(Sorted(got.Keys.Except(expected.Keys)))}");
    }

    /// <summary>Write every row at version 1 with a seed value; unprocessed puts are resent a few times.</summary>
    private static async Task Seed(IAmazonDynamoDB ddb, string table)
    {
        var pending = new Dictionary<string, List<WriteRequest>>
        {
            [table] = [.. Enumerable.Range(0, Rows).Select(n => new WriteRequest(new PutRequest(Item(("pk", S(Row(n))), ("ver", N("1")), ("val", S("seed"))))))],
        };
        for (var attempt = 0; attempt < 6; attempt++)
        {
            pending = (await ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = pending })).UnprocessedItems ?? [];
            if (pending.Count == 0)
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0, 0.25 * Math.Pow(2, attempt))));
        }

        throw Fail($"seeding left {pending.GetValueOrDefault(table)?.Count ?? 0} puts unprocessed");
    }

    /// <summary>pk -> val over the whole table, strongly consistent.</summary>
    private static async Task<Dictionary<string, string>> Stored(IAmazonDynamoDB ddb, string table)
    {
        var output = new Dictionary<string, string>(StringComparer.Ordinal);
        var request = new ScanRequest { TableName = table, ConsistentRead = true };
        while (true)
        {
            var page = await ddb.ScanAsync(request);
            foreach (var item in page.Items)
            {
                output[item["pk"].S] = item["val"].S;
            }

            if (page.LastEvaluatedKey is not { Count: > 0 })
            {
                return output;
            }

            request.ExclusiveStartKey = page.LastEvaluatedKey;
        }
    }

    /// <summary>A statement response as boto3 hands it back: only the members present.</summary>
    private static Dictionary<string, object?> Slot(BatchStatementResponse r)
    {
        var slot = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (r.Error is { } e)
        {
            slot["Error"] = new Dictionary<string, object?> { ["Code"] = e.Code, ["Message"] = e.Message, ["Item"] = e.Item };
        }

        if (r.TableName is not null)
        {
            slot["TableName"] = r.TableName;
        }

        if (r.Item is not null)
        {
            slot["Item"] = r.Item;
        }

        return slot;
    }
}
