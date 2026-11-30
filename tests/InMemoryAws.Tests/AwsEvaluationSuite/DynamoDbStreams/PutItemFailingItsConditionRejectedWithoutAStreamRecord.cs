// Translated from behavioral/dynamodbstreams/check_put_item_failing_its_condition_rejected_without_a_stream_record.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using Reader = InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreamShardReader;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreams;

/// <summary>dynamodbstreams.put-item-failing-its-condition-rejected-without-a-stream-record</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemFailingItsConditionRejectedWithoutAStreamRecord
{
    private const string Check = "put-item-failing-its-condition-rejected-without-a-stream-record";

    /// <summary>How long a wait may run: the runner's remaining time less a cleanup share, with a floor.</summary>
    private static double SecondsForWait(FidelityContext ctx, double keepSeconds = 45.0, double leastSeconds = 20.0) =>
        Math.Max(leastSeconds, ctx.TimeLeftSeconds - keepSeconds);

    /// <summary>
    /// A PutItem refused by its ConditionExpression writes no stream record and leaves the item;
    /// the same condition on a new key, and a met condition on the item, each stream one record.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.ConditionExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodbstreams.put-item-failing-its-condition-rejected-without-a-stream-record")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        var table = FidelityContext.UniqueName("sim2real-condput-");
        var made = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("sku", ScalarAttributeType.S)],
            KeySchema = [new("sku", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_AND_OLD_IMAGES },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 25));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);
        var arn = made.TableDescription.LatestStreamArn;
        var reader = new Reader(streams, arn);
        await reader.Ready(SecondsForWait(ctx), "the new table's stream never became readable");

        var held = Item(("sku", S("crate-a")));
        var original = Item(("sku", S("crate-a")), ("rev", N("1")), ("bin", S("north")));
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = original });
        const string never = "records never matched within";
        var seen = await reader.Until(rs => Reader.ForKey(rs, held).Count > 0, SecondsForWait(ctx), never);
        var heldNames = Reader.ForKey(seen, held).Select(r => r.EventName?.Value).ToList();
        Ensure(heldNames.SequenceEqual(["INSERT"]),
            $"the first PutItem must stream one INSERT, got {Py.Repr(seen.Select(r => r.EventName?.Value).ToList())}");

        // Create-only-if-absent against an item that exists: the one broken thing.
        var clash = Item(("sku", S("crate-a")), ("rev", N("9")), ("bin", S("south")));
        var exc = await DynamoDbItemChecks.Refusal(
            () => ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = clash,
                ConditionExpression = "attribute_not_exists(sku)",
                ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            }),
            answer => $"the write was expected to be refused, but it returned {answer}");
        Ensure(exc.CodeAndMessage() == ("ConditionalCheckFailedException", "The conditional request failed"),
            "expected ConditionalCheckFailedException 'The conditional request failed', got "
            + $"{Py.Repr(exc.CodeAndMessage())}");
        Ensure(Py.Equal(exc.OldItem(), original),
            $"ALL_OLD on a failed condition must return the stored item {Py.Repr(original)}, got {Py.Repr(exc.OldItem())}");
        var kept = await ddb.ConsistentItem(table, held);
        Ensure(Py.Equal(kept, original), $"the refused PutItem must leave the item as it was, got {Py.Repr(kept)}");

        // Positive controls: the same condition on an absent key, then a met condition on the item.
        var fresh = Item(("sku", S("crate-b")));
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = Item(("sku", S("crate-b")), ("rev", N("1"))),
            ConditionExpression = "attribute_not_exists(sku)",
        });
        var replaced = Item(("sku", S("crate-a")), ("rev", N("2")), ("bin", S("east")));
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = replaced,
            ConditionExpression = "rev = :r",
            ExpressionAttributeValues = Item((":r", N("1"))),
        });

        var after = await reader.Until(rs => Reader.ForKey(rs, fresh).Count > 0 && Reader.ForKey(rs, held).Count > 0, SecondsForWait(ctx), never);
        var mine = Reader.ForKey(after, held);
        // Per-item ordering puts any record of the refused write ahead of the met-condition MODIFY.
        Ensure(mine.Select(r => r.EventName?.Value).SequenceEqual(["MODIFY"]),
            "after its INSERT the item must stream only the met-condition MODIFY, got "
            + $"{Py.Repr(mine.Select(r => (r.EventName?.Value, r.Dynamodb.NewImage)).ToList())}");
        Ensure(Py.Equal(mine[0].Dynamodb.OldImage, original),
            $"the MODIFY's OldImage must be the item the refusal kept, got {Py.Repr(mine[0].Dynamodb.OldImage)}");
        Ensure(Py.Equal(mine[0].Dynamodb.NewImage, replaced),
            $"the MODIFY's NewImage must be the replacing item, got {Py.Repr(mine[0].Dynamodb.NewImage)}");
        var other = Reader.ForKey(after, fresh);
        Ensure(other.Select(r => r.EventName?.Value).SequenceEqual(["INSERT"]),
            $"attribute_not_exists on a new key must stream one INSERT, got {Py.Repr(other.Select(r => r.EventName?.Value).ToList())}");
    }
}
