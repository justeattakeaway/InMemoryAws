// Translated from behavioral/dynamodb/check_update_item_on_an_absent_key_streams_an_insert_then_a_modify.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreamTables;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-on-an-absent-key-streams-an-insert-then-a-modify</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemOnAnAbsentKeyStreamsAnInsertThenAModify
{
    private const string Check = "update-item-on-an-absent-key-streams-an-insert-then-a-modify";

    /// <summary>
    /// An UpdateItem that creates the item streams an INSERT, not a MODIFY; the next update streams the MODIFY.
    ///
    /// A consumer keyed on eventName treats an upsert as a creation, with ADD counting from zero.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Streams.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-on-an-absent-key-streams-an-insert-then-a-modify")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var (name, stream) = await StreamTable(ctx, ddb, StreamViewType.NEW_IMAGE, Check);
        var key = Item(("id", S("bat-req-upsert-001")));

        var created = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "SET #s = :s ADD attempts :one",
            ExpressionAttributeNames = Names(("#s", "state")),
            ExpressionAttributeValues = Item((":s", S("BUFFER")), (":one", N("1"))),
            ReturnValues = ReturnValue.ALL_OLD,
        });
        Ensure(
            created.Attributes is not { Count: > 0 },
            $"ALL_OLD on an update that created the item returned {Py.Repr(created.Attributes)}; " +
            "there was no prior item");
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "SET #s = :s ADD attempts :one",
            ExpressionAttributeNames = Names(("#s", "state")),
            ExpressionAttributeValues = Item((":s", S("IN_PROGRESS")), (":one", N("1"))),
        });

        var first = Item(("id", S("bat-req-upsert-001")), ("state", S("BUFFER")), ("attempts", N("1")));
        var second = Item(("id", S("bat-req-upsert-001")), ("state", S("IN_PROGRESS")), ("attempts", N("2")));
        var stored = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = key, ConsistentRead = true })).Item;
        Ensure(Py.Equal(stored, second), $"GetItem after both updates returned {Py.Repr(stored)}, expected {Py.Repr(second)}");

        var recs = await StreamRecords(ctx, stream, 2);
        var names = recs.Select(r => r.EventName?.Value).ToList();
        Ensure(
            Py.Equal(names, new[] { "INSERT", "MODIFY" }),
            $"an UpdateItem that creates the item must stream INSERT, the next one MODIFY; got {Py.Repr(names)}");
        var (ins, mod) = (recs[0].Dynamodb, recs[1].Dynamodb);
        Ensure(
            Py.Equal(ins.NewImage, first),
            $"the INSERT's NewImage is {Py.Repr(ins.NewImage)}, expected {Py.Repr(first)}");
        Ensure(
            Py.Equal(mod.NewImage, second),
            $"the MODIFY's NewImage is {Py.Repr(mod.NewImage)}, expected {Py.Repr(second)}");
        foreach (var r in recs)
        {
            var img = r.Dynamodb;
            Ensure(
                img.OldImage is null,
                $"a NEW_IMAGE stream's {r.EventName?.Value} record carries OldImage {Py.Repr(img.OldImage)}");
            Ensure(Py.Equal(img.Keys, key), $"the {r.EventName?.Value} record carries Keys {Py.Repr(img.Keys)}");
        }
    }
}
