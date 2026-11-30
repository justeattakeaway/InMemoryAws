// Translated from behavioral/dynamodb/check_put_item_replacing_an_item_streams_the_dropped_attributes_only_in_the_old_image.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreamTables;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.put-item-replacing-an-item-streams-the-dropped-attributes-only-in-the-old-image</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemReplacingAnItemStreamsTheDroppedAttributesOnlyInTheOldImage
{
    private const string Check = "put-item-replacing-an-item-streams-the-dropped-attributes-only-in-the-old-image";

    /// <summary>
    /// A PutItem over an existing key replaces the whole item: its MODIFY's OldImage keeps the dropped attributes, NewImage lacks them.
    ///
    /// An UpdateItem REMOVE streams the same way, so a consumer diffing images sees every deletion.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Streams.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.put-item-replacing-an-item-streams-the-dropped-attributes-only-in-the-old-image")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var (name, stream) = await StreamTable(ctx, ddb, StreamViewType.NEW_AND_OLD_IMAGES, Check);
        var key = Item(("id", S("reg-req-replace-001")));
        var v1 = Item(("id", S("reg-req-replace-001")), ("state", S("BUFFER")), ("owner", S("Flint")), ("buffer_expires_at", N("1700000300")));
        var v2 = Item(("id", S("reg-req-replace-001")), ("state", S("IN_PROGRESS")));
        var v3 = Item(("id", S("reg-req-replace-001")), ("note", S("requeued")));

        await ddb.PutItemAsync(name, v1);
        await ddb.PutItemAsync(name, v2);
        var stored = await ddb.ConsistentItem(name, key);
        Ensure(
            Py.Equal(stored, v2),
            $"GetItem after the replacing PutItem returned {Py.Repr(stored)}, expected exactly {Py.Repr(v2)}: a " +
            "PutItem replaces the item, it does not merge attributes");
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "REMOVE #s SET note = :n",
            ExpressionAttributeNames = Names(("#s", "state")),
            ExpressionAttributeValues = Item((":n", S("requeued"))),
        });
        stored = await ddb.ConsistentItem(name, key);
        Ensure(Py.Equal(stored, v3), $"GetItem after the REMOVE update returned {Py.Repr(stored)}, expected {Py.Repr(v3)}");

        var recs = await StreamRecords(ctx, stream, 3);
        var names = recs.Select(r => r.EventName?.Value).ToList();
        Ensure(
            Py.Equal(names, new[] { "INSERT", "MODIFY", "MODIFY" }),
            $"a put, a replacing put and an update must stream INSERT, MODIFY, MODIFY; got {Py.Repr(names)}");
        var (ins, put, upd) = (recs[0].Dynamodb, recs[1].Dynamodb, recs[2].Dynamodb);
        Ensure(
            Py.Equal(ins.NewImage, v1) && ins.OldImage is null,
            $"the INSERT carries NewImage {Py.Repr(ins.NewImage)} OldImage {Py.Repr(ins.OldImage)}");
        Ensure(
            Py.Equal(put.OldImage, v1),
            $"the replacing PutItem's OldImage is {Py.Repr(put.OldImage)}, expected the whole prior " +
            $"item {Py.Repr(v1)} including the attributes the new item drops");
        Ensure(
            Py.Equal(put.NewImage, v2),
            $"the replacing PutItem's NewImage is {Py.Repr(put.NewImage)}, expected exactly {Py.Repr(v2)}");
        Ensure(
            Py.Equal(upd.OldImage, v2) && Py.Equal(upd.NewImage, v3),
            $"the REMOVE update streams OldImage {Py.Repr(upd.OldImage)} NewImage " +
            $"{Py.Repr(upd.NewImage)}, expected {Py.Repr(v2)} then {Py.Repr(v3)}");
        foreach (var r in recs)
        {
            Ensure(Py.Equal(r.Dynamodb.Keys, key), $"the {r.EventName?.Value} record carries Keys {Py.Repr(r.Dynamodb.Keys)}");
        }
    }
}
