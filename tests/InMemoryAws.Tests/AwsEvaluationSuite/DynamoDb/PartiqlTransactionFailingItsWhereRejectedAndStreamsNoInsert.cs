// Translated from behavioral/dynamodb/check_partiql_transaction_failing_its_where_rejected_and_streams_no_insert.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using Streams = Amazon.DynamoDBStreams.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-transaction-failing-its-where-rejected-and-streams-no-insert</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlTransactionFailingItsWhereRejectedAndStreamsNoInsert
{
    private const string Check = "partiql-transaction-failing-its-where-rejected-and-streams-no-insert";

    /// <summary>
    /// An ExecuteTransaction whose UPDATE WHERE condition is false is refused with
    /// TransactionCanceledException; its INSERT stores and streams nothing, and the identical
    /// transaction succeeds once the condition holds.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-transaction-failing-its-where-rejected-and-streams-no-insert")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        var (table, arn) = await Ledger(ctx, ddb);

        var src = Item(("acct", S("src")));
        var dst = Item(("acct", S("dst")));
        await ddb.PutItemAsync(table, src.Plus(("bal", N("5"))));

        List<ParameterizedStatement> stmts =
        [
            new ParameterizedStatement
            {
                Statement = $"INSERT INTO \"{table}\" VALUE {{'acct': ?, 'bal': ?}}",
                Parameters = [S("dst"), N("10")],
            },
            new ParameterizedStatement
            {
                Statement = $"UPDATE \"{table}\" SET bal = bal - ? WHERE acct = ? AND bal >= ?",
                Parameters = [N("10"), S("src"), N("10")],
            },
        ];
        var err = await Refusal(
            () => ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest { TransactStatements = stmts }),
            output => $"the transaction with a false WHERE was accepted: {output}");
        var pair = err.CodeAndMessage();
        Ensure(
            pair == (
                "TransactionCanceledException",
                "Transaction cancelled, please refer cancellation reasons for specific reasons " +
                "[None, ConditionalCheckFailed]"),
            $"the refused transaction answered {Py.Repr(pair)}");
        var codes = (err.CancellationReasons() ?? []).Select(c => c.Code).ToList();
        Ensure(
            codes.SequenceEqual(["None", "ConditionalCheckFailed"]),
            $"one cancellation reason per statement, in order, expected; got {Py.Repr(codes)}");
        foreach (var (key, want) in new[] { (dst, null), (src, src.Plus(("bal", N("5")))) })
        {
            var held = await ddb.ConsistentItem(table, key);
            Ensure(Py.Equal(held, want), $"after the refusal {Py.Repr(key)} must hold {Py.Repr(want)}, found {Py.Repr(held)}");
        }

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = src,
            UpdateExpression = "SET bal = :b",
            ExpressionAttributeValues = Item((":b", N("15"))),
        });
        await ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest { TransactStatements = stmts });
        foreach (var (key, want) in new[] { (dst, dst.Plus(("bal", N("10")))), (src, src.Plus(("bal", N("5")))) })
        {
            var held = await ddb.ConsistentItem(table, key);
            Ensure(Py.Equal(held, want), $"after the accepted transaction {Py.Repr(key)} must hold {Py.Repr(want)}, got {Py.Repr(held)}");
        }

        // One item's records keep write order, so a record of the refused INSERT would precede this.
        bool Enough(List<Streams.Record> rs)
        {
            var debited = rs.Where(x => Py.Equal(x.Dynamodb.NewImage, src.Plus(("bal", N("5"))))).ToList();
            return rs.Exists(x => Py.Equal(x.Dynamodb.Keys, dst)) && debited.Count >= 2;
        }

        var recs = await Records(new DynamoDbStreamShardReader(streams, arn), Enough, WaitEnd(ctx));
        var dstRecs = DynamoDbStreamShardReader.ForKey(recs, dst).Select(x => (x.EventName?.Value, x.Dynamodb.NewImage)).ToList();
        Ensure(
            dstRecs.Count == 1 && dstRecs[0].Value == "INSERT" && Py.Equal(dstRecs[0].NewImage, dst.Plus(("bal", N("10")))),
            $"the inserted item must stream once, from the accepted transaction; got {Py.Repr(dstRecs)}");
        var srcBals = DynamoDbStreamShardReader.ForKey(recs, src).Select(x => x.Dynamodb.NewImage?.GetValueOrDefault("bal")).ToList();
        Ensure(
            Py.Equal(srcBals, new List<AttributeValue> { N("5"), N("15"), N("5") }),
            "the source item must stream its put, the top-up and the accepted debit only; got " +
            $"balances {Py.Repr(srcBals)}");
    }

    /// <summary>Deadline for a wait, leaving <paramref name="keepSeconds"/> of the runner's budget for cleanup.</summary>
    private static DateTimeOffset WaitEnd(FidelityContext ctx, double keepSeconds = 60.0) =>
        FidelityTime.UtcNow + TimeSpan.FromSeconds(Math.Max(20.0, ctx.TimeLeftSeconds - keepSeconds));

    /// <summary>Issue DeleteTable and poll DescribeTable to not-found.</summary>
    private static async Task DeleteAndWait(IAmazonDynamoDB ddb, string name)
    {
        var error = await FidelityContext.CaptureError(() => ddb.DeleteTableAsync(name));
        if (error?.Code == "ResourceNotFoundException")
        {
            return;
        }

        if (error is not null)
        {
            throw error.Exception;
        }

        for (var i = 0; i < 90; i++)
        {
            error = await FidelityContext.CaptureError(() => ddb.DescribeTableAsync(name));
            if (error?.Code == "ResourceNotFoundException")
            {
                return;
            }

            if (error is not null)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"{Py.Repr(name)} was not deleted within 180 s");
    }

    /// <summary>An on-demand table keyed by <c>acct</c> with a NEW_IMAGE stream: (name, stream ARN).</summary>
    private static async Task<(string Name, string StreamArn)> Ledger(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var name = FidelityContext.UniqueName("sim2real-pqtx-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            KeySchema = [new KeySchemaElement("acct", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("acct", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_IMAGE },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DeleteAndWait(ddb, name));
        var end = WaitEnd(ctx);
        while (true)
        {
            var info = (await ddb.DescribeTableAsync(name)).Table;
            if (info.TableStatus?.Value == "ACTIVE" && !string.IsNullOrEmpty(info.LatestStreamArn))
            {
                return (name, info.LatestStreamArn);
            }

            if (FidelityTime.UtcNow > end)
            {
                throw Fail($"table left in {Py.Repr(info.TableStatus)} with no stream ARN");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Reads all shards from TRIM_HORIZON, continuing each shard's iterator, until <paramref name="enough"/>.</summary>
    private static async Task<List<Streams.Record>> Records(
        DynamoDbStreamShardReader reader, Func<List<Streams.Record>, bool> enough, DateTimeOffset end)
    {
        var seen = new List<Streams.Record>();
        while (true)
        {
            seen.AddRange(await reader.Pull());
            if (enough(seen))
            {
                return seen;
            }

            if (FidelityTime.UtcNow > end)
            {
                throw Fail($"awaited records absent; stream has {DynamoDbStreamShardReader.Summary(seen)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
