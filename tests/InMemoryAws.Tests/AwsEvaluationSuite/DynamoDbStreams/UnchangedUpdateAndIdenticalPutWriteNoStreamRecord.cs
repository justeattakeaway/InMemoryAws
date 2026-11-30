// Translated from behavioral/dynamodbstreams/check_unchanged_update_and_identical_put_write_no_stream_record.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Numerics;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using Reader = InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreamShardReader;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreams;

/// <summary>dynamodbstreams.unchanged-update-and-identical-put-write-no-stream-record</summary>
[Category("AwsEvaluationSuite")]
public sealed class UnchangedUpdateAndIdenticalPutWriteNoStreamRecord
{
    private const string Check = "unchanged-update-and-identical-put-write-no-stream-record";

    /// <summary>Seconds a wait may take: what the runner leaves, less a cleanup reserve, never below floor.</summary>
    private static double WaitBudget(FidelityContext ctx, double reserveSeconds = 45.0, double floorSeconds = 20.0) =>
        Math.Max(floorSeconds, ctx.TimeLeftSeconds - reserveSeconds);

    /// <summary>An on-demand table with a NEW_AND_OLD_IMAGES stream: (table name, stream ARN).</summary>
    private static async Task<(string Name, string Arn)> StreamedTable(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var name = FidelityContext.UniqueName("sim2real-noopcap-");
        var made = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new("id", ScalarAttributeType.S)],
            KeySchema = [new("id", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_AND_OLD_IMAGES },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, name, waitMaxAttempts: 25));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 60);
        var arn = made.TableDescription.LatestStreamArn;
        Ensure(!string.IsNullOrEmpty(arn), $"CreateTable with a stream returned no LatestStreamArn: {Py.Repr(made.TableDescription.TableName)}");
        return (name, arn);
    }

    /// <summary>
    /// An UpdateItem that sets every attribute to its stored value, and a PutItem of the identical
    /// item, write no stream record; the item's next changing update is the record after its INSERT.
    /// Reference: https://repost.aws/knowledge-center/dynamodb-missing-records-streams
    /// </summary>
    [Test]
    [DisplayName("dynamodbstreams.unchanged-update-and-identical-put-write-no-stream-record")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        var (table, arn) = await StreamedTable(ctx, ddb);
        var reader = new Reader(streams, arn);
        await reader.Ready(WaitBudget(ctx));

        var key = Item(("id", S("gadget-7")));
        var item = Item(("id", S("gadget-7")), ("qty", N("4")), ("colour", S("teal")));
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = item });
        var inserted = await reader.Until(rs => Reader.ForKey(rs, key).Count > 0, WaitBudget(ctx));
        var first = Reader.ForKey(inserted, key);
        Ensure(first.Select(r => r.EventName?.Value).SequenceEqual(["INSERT"]),
            $"the first write must reach the stream as one INSERT; got {Py.Repr(first.Select(r => r.EventName?.Value).ToList())}");

        // Neither write below changes any attribute of the stored item.
        var same = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET qty = :q, colour = :c",
            ExpressionAttributeValues = Item((":q", N("4")), (":c", S("teal"))),
            ReturnValues = ReturnValue.ALL_NEW,
        });
        Ensure(Py.Equal(same.Attributes, item),
            $"an UpdateItem to the stored values must leave the item as it was; got {Py.Repr(same.Attributes)}");
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = item });
        var stored = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(stored, item), $"the item must be unchanged by both writes; GetItem returned {Py.Repr(stored)}");

        // A changing update: per-item ordering puts any record of the writes above before this one.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET qty = :q",
            ExpressionAttributeValues = Item((":q", N("5"))),
        });
        var later = await reader.Until(
            rs => Reader.ForKey(rs, key).Any(r => r.EventName?.Value == "MODIFY"
                && r.Dynamodb.NewImage is { } image && image.TryGetValue("qty", out var qty) && Py.Equal(qty, N("5"))),
            WaitBudget(ctx));
        var mine = Reader.ForKey(later, key);
        var names = mine.Select(r => r.EventName?.Value).ToList();
        Ensure(names.SequenceEqual(["MODIFY"]),
            "after the INSERT, the only record for the item must be the changing update's MODIFY; "
            + $"got {Py.Repr(names)} with images "
            + $"{Py.Repr(mine.Select(r => (r.Dynamodb.OldImage, r.Dynamodb.NewImage)).ToList())}");
        var payload = mine[0].Dynamodb;
        Ensure(Py.Equal(payload.OldImage, item), $"the MODIFY's OldImage must be the unchanged item {Py.Repr(item)}, got {Py.Repr(payload.OldImage)}");
        var wantNew = Item(("id", S("gadget-7")), ("qty", N("5")), ("colour", S("teal")));
        Ensure(Py.Equal(payload.NewImage, wantNew),
            $"the MODIFY's NewImage must carry qty 5 and the other attributes as stored, got {Py.Repr(payload.NewImage)}");
        Ensure(BigInteger.Parse(payload.SequenceNumber, CultureInfo.InvariantCulture)
                > BigInteger.Parse(first[0].Dynamodb.SequenceNumber, CultureInfo.InvariantCulture),
            "the MODIFY's sequence number must follow the INSERT's");
    }
}
