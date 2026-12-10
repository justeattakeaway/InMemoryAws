// Translated from behavioral/dynamodb/check_update_item_upsert_refused_until_new_table_is_active_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-upsert-refused-until-new-table-is-active-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemUpsertRefusedUntilNewTableIsActiveRejected
{
    private const string Check = "update-item-upsert-refused-until-new-table-is-active-rejected";
    private static readonly (string?, string?) RefusedBeforeActive = ("ResourceNotFoundException", "Requested resource not found");

    /// <summary>At most this many upserts are sent before the table is known to be ACTIVE.</summary>
    private const int TriesWhileNew = 20;

    /// <summary>An on-demand table with a composite key and no indexes is ACTIVE well inside this bound.</summary>
    private const double ReadyWithinSeconds = 240.0;

    /// <summary>
    /// An upsert to a newly created table may be refused only as ResourceNotFoundException, and a
    /// refused upsert creates no item; on the ACTIVE table the same upsert creates the item with the
    /// added value, and the partition holds exactly the accepted upserts, each counted once.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_CreateTable.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_UpdateItem.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-upsert-refused-until-new-table-is-active-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-upsnew-");
        var answer = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("sk", KeyType.RANGE)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("sk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropTable(ddb, table));
        var started = answer.TableDescription.TableStatus?.Value;
        Ensure(started is "CREATING" or "ACTIVE", $"CreateTable reported {Py.Repr(started)}; the model allows CREATING or ACTIVE here");

        var turnedAway = new List<string>();
        var taken = new List<string>();
        for (var n = 0; n < TriesWhileNew; n++)
        {
            var sort = $"while-new-{n:00}";
            var error = await FidelityContext.CaptureError(() => Bump(ddb, table, sort));
            if (error is not null)
            {
                var seen = (error.Code, error.Message ?? string.Empty);
                Ensure(
                    seen == RefusedBeforeActive,
                    $"the upsert {Py.Repr(sort)} to the new table was turned away with {Py.Repr(seen)}, expected {Py.Repr(RefusedBeforeActive)}");
                turnedAway.Add(sort);
                await FidelityTime.Delay(TimeSpan.FromSeconds(1)); // the new table does not take upserts yet; try the next sort key
                continue;
            }

            taken.Add(sort);
            break;
        }

        var until = Math.Max(1.0, Math.Min(ReadyWithinSeconds, ctx.TimeLeftSeconds - 5.0));
        var clock = FidelityTime.StartNew();
        string? state;
        while ((state = (await ddb.DescribeTableAsync(table)).Table.TableStatus?.Value) != "ACTIVE")
        {
            Ensure(clock.Elapsed.TotalSeconds < until, $"DescribeTable still reports {Py.Repr(state)}, never ACTIVE");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var made = (await Bump(ddb, table, "once-active", ReturnValue.ALL_NEW)).Attributes;
        taken.Add("once-active");
        Ensure(
            made.TryGetValue("hits", out var hits) && Py.Equal(hits, N("1")),
            $"the upsert on the ACTIVE table returned {Py.Repr(made)}; hits should start at 1");

        var rows = new Dictionary<string, Dictionary<string, AttributeValue>>(StringComparer.Ordinal);
        Dictionary<string, AttributeValue>? start = null;
        do
        {
            var page = await ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                ConsistentRead = true,
                KeyConditionExpression = "pk = :p",
                ExpressionAttributeValues = Item((":p", S("counter"))),
                ExclusiveStartKey = start,
            });
            foreach (var item in page.Items ?? [])
            {
                rows[item["sk"].S] = item;
            }

            start = page.LastEvaluatedKey is { Count: > 0 } last ? last : null;
        }
        while (start is not null);

        static List<string> Sorted(IEnumerable<string> k) => [.. k.OrderBy(x => x, StringComparer.Ordinal)];
        Ensure(
            Sorted(rows.Keys).SequenceEqual(Sorted(taken)),
            $"the partition holds sort keys {Py.Repr(Sorted(rows.Keys))}, expected exactly the accepted upserts " +
            $"{Py.Repr(Sorted(taken))} and none of those turned away {Py.Repr(Sorted(turnedAway))}");
        var counts = rows.ToDictionary(r => r.Key, r => r.Value.GetValueOrDefault("hits"), StringComparer.Ordinal);
        Ensure(
            counts.Values.All(v => v is not null && Py.Equal(v, N("1"))),
            $"each accepted upsert adds 1 exactly once, but hits read {Py.Repr(counts)}");
    }

    /// <summary>An UpdateItem that adds 1 to <c>hits</c> on (pk=counter, sk=sort), creating the item if absent.</summary>
    private static Task<UpdateItemResponse> Bump(IAmazonDynamoDB ddb, string table, string sort, ReturnValue? returnValues = null) =>
        ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("counter")), ("sk", S(sort))),
            UpdateExpression = "ADD hits :one",
            ExpressionAttributeValues = Item((":one", N("1"))),
            ReturnValues = returnValues,
        });

    /// <summary>DeleteTable, retried while the table is still being created, then a wait until it is gone.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string table)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                await ddb.DeleteTableAsync(table);
                break;
            }
            catch (ResourceNotFoundException)
            {
                return;
            }
            catch (ResourceInUseException) when (attempt != 9)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(8.0, 1.0 * Math.Pow(2, attempt))));
            }
        }

        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 120);
    }
}
