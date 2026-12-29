// Translated from behavioral/dynamodb/check_update_item_add_onto_string_rejected_and_streams_no_record.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using IAmazonDynamoDBStreams = Amazon.DynamoDBStreams.IAmazonDynamoDBStreams;
using Streams = Amazon.DynamoDBStreams.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-add-onto-string-rejected-and-streams-no-record</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAddOntoStringRejectedAndStreamsNoRecord
{
    private const string Check = "update-item-add-onto-string-rejected-and-streams-no-record";

    /// <summary>
    /// UpdateItem ADD onto a string attribute is refused with ValidationException, leaves the item
    /// as stored and streams no record; ADD onto the item's number attribute is accepted and
    /// streams one MODIFY whose OldImage is the untouched item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-add-onto-string-rejected-and-streams-no-record")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        var (table, arn) = await CounterTable(ctx, ddb);

        var key = Item(("k", S("meter")));
        var item = Spread(key, ("label", S("seven")), ("hits", N("7")));
        await ddb.PutItemAsync(table, item);

        Task<UpdateItemResponse> Add(string attr) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = $"ADD {attr} :one",
            ExpressionAttributeValues = Item((":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var got = await RefusedWith(() => Add("label"), answer => $"ADD onto a string attribute was accepted: {answer}");
        Ensure(
            got == ("ValidationException", "An operand in the update expression has an incorrect data type"),
            $"ADD onto a string answered {Py.Repr(got)}");
        var held = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(held, item), $"the refused ADD must leave the item as stored, found {Py.Repr(held)}");

        var resp = await Add("hits");
        Ensure(
            Py.Equal(resp.Attributes, Item(("hits", N("8")))),
            $"ADD onto the number attribute must yield hits 8, got {Py.Repr(resp.Attributes)}");
        held = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(held, Spread(item, ("hits", N("8")))), $"after the accepted ADD the item is {Py.Repr(held)}");

        // An item's records keep write order, so a record of the refused ADD would sit before the
        // MODIFY of the accepted one.
        var bumped = Spread(item, ("hits", N("8")));
        var recs = await Gather(streams, arn, rs => rs.Any(r => Py.Equal(r.Dynamodb.NewImage, bumped)), Limit(ctx));
        var mine = recs.Where(r => Py.Equal(r.Dynamodb.Keys, key))
            .Select(r => (r.EventName?.Value, r.Dynamodb.OldImage, r.Dynamodb.NewImage)).ToList();
        Ensure(
            Py.Equal(mine, new object[] { ("INSERT", (object?)null, item), ("MODIFY", item, bumped) }),
            $"the item must stream its INSERT and one MODIFY from the stored item only, got {Py.Repr(mine)}");
    }

    /// <summary>The latest time a wait may run to, holding back time for cleanup.</summary>
    private static DateTimeOffset Limit(FidelityContext ctx, double holdBackSeconds = 60.0) =>
        FidelityTime.UtcNow + TimeSpan.FromSeconds(Math.Max(20.0, ctx.TimeLeftSeconds - holdBackSeconds));

    /// <summary>DeleteTable followed by a bounded poll until the table is not found.</summary>
    private static Func<Task> Drop(IAmazonDynamoDB ddb, string name) => async () =>
    {
        try
        {
            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
            return;
        }

        for (var i = 0; i < 90; i++)
        {
            try
            {
                await ddb.DescribeTableAsync(name);
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"DeleteTable of {Py.Repr(name)} had not finished after 180 s");
    };

    /// <summary>On-demand table with a NEW_AND_OLD_IMAGES stream; returned once ACTIVE as (name, stream ARN).</summary>
    private static async Task<(string Name, string StreamArn)> CounterTable(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var name = FidelityContext.UniqueName("sim2real-addstr-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            KeySchema = [new KeySchemaElement("k", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("k", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_AND_OLD_IMAGES },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Drop(ddb, name));
        var end = Limit(ctx);
        while (true)
        {
            var tbl = (await ddb.DescribeTableAsync(name)).Table;
            if (tbl.TableStatus?.Value == "ACTIVE" && !string.IsNullOrEmpty(tbl.LatestStreamArn))
            {
                return (name, tbl.LatestStreamArn);
            }

            if (FidelityTime.UtcNow > end)
            {
                throw Fail($"table never reached ACTIVE with a stream, last {Py.Repr(tbl.TableStatus)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Stream records across all shards from TRIM_HORIZON, polled until <paramref name="complete"/>(records).</summary>
    private static async Task<List<Streams.Record>> Gather(
        IAmazonDynamoDBStreams streams, string arn, Func<List<Streams.Record>, bool> complete, DateTimeOffset end)
    {
        var reader = new DynamoDbStreamShardReader(streams, arn);
        var acc = new List<Streams.Record>();
        while (true)
        {
            acc.AddRange(await reader.Pull());
            if (complete(acc))
            {
                return acc;
            }

            if (FidelityTime.UtcNow > end)
            {
                throw Fail(
                    "stream lacks the awaited records; it holds " +
                    Py.Repr(acc.Select(r => (r.EventName?.Value, r.Dynamodb.OldImage)).ToList()));
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
