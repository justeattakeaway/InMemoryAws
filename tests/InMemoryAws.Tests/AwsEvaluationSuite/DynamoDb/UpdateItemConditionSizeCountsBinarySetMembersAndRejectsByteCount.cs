// Translated from behavioral/dynamodb/check_update_item_condition_size_counts_binary_set_members_and_rejects_byte_count.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-size-counts-binary-set-members-and-rejects-byte-count</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionSizeCountsBinarySetMembersAndRejectsByteCount
{
    private const string Check = "update-item-condition-size-counts-binary-set-members-and-rejects-byte-count";

    private const string Condition = "size(#blobs) = :want";

    private const string Refused = "The conditional request failed";

    /// <summary>The check's <c>_attempts</c>: waiter attempts that fit what is left of the check's time.</summary>
    private static int Attempts(FidelityContext ctx, int delaySeconds) =>
        Math.Max(10, (int)Math.Floor(Math.Min(ctx.TimeLeftSeconds, 240) / delaySeconds));

    /// <summary>
    /// size() of a binary set in an UpdateItem condition is its member count, never its byte total,
    /// and it follows an ADD that merges a duplicate; a condition holding the byte total or a stale
    /// count is refused with the item unchanged.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-size-counts-binary-set-members-and-rejects-byte-count")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bsize-");

        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: Attempts(ctx, 2))());
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: Attempts(ctx, 2));

        var key = Item(("id", S("row-1")));

        // Two members whose bytes total four: a byte count and a member count disagree.
        await ddb.PutItemAsync(table, Item(("id", S("row-1")), ("blobs", BS([0x01, 0x02, 0x03], [0x04])), ("hits", N("0"))));

        async Task<Dictionary<string, AttributeValue>> Stored()
        {
            var item = await ddb.ConsistentItem(table, key);
            Ensure(item is not null, $"item {Py.Repr(key)} is missing from the table");
            return item;
        }

        Func<Task<UpdateItemResponse>> Bump(int want, int hits) => () => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = :hits",
            ConditionExpression = Condition,
            ExpressionAttributeNames = Names(("#blobs", "blobs")),
            ExpressionAttributeValues = Item(
                (":want", N(want.ToString(CultureInfo.InvariantCulture))),
                (":hits", N(hits.ToString(CultureInfo.InvariantCulture)))),
            ReturnValues = ReturnValue.UPDATED_NEW,
            ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
        });

        static Task<AwsError> Refuse(Func<Task<UpdateItemResponse>> call) =>
            Refusal(call, answer => $"expected a refusal, but the update succeeded: {answer}");

        var exc = await Refuse(Bump(4, 1));
        var (code, message) = exc.CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ConditionalCheckFailedException", Refused)),
            $"size(blobs) = 4 over a two-member binary set gave {Py.Repr((code, message))}");
        var old = exc.OldItem() ?? [];
        Ensure(
            Py.Equal(SortedBytes(old.GetValueOrDefault("blobs")?.BS), new List<byte[]> { new byte[] { 0x01, 0x02, 0x03 }, new byte[] { 0x04 } }),
            $"the refusal's prior item carried blobs {Py.Repr(old.GetValueOrDefault("blobs"))}");
        var after = await Stored();
        Ensure(Py.Equal(after["hits"], N("0")), $"a refused update still wrote hits {Py.Repr(after["hits"])}");

        var done = await Bump(2, 1)();
        Ensure(
            Py.Equal(done.Attributes, Item(("hits", N("1")))),
            $"size(blobs) = 2 update returned {Py.Repr(done.Attributes)}");
        Ensure(Py.Equal((await Stored())["hits"], N("1")), "the accepted update left hits unchanged");

        // ADD merges into the set: b"\x04" is already a member, so only one member is new.
        var grown = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD #blobs :more",
            ConditionExpression = Condition,
            ExpressionAttributeNames = Names(("#blobs", "blobs")),
            ExpressionAttributeValues = Item((":want", N("2")), (":more", BS([0x04], [0x05, 0x06]))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        var three = new List<byte[]> { new byte[] { 0x01, 0x02, 0x03 }, new byte[] { 0x04 }, new byte[] { 0x05, 0x06 } };
        Ensure(
            Py.Equal(SortedBytes(grown.Attributes["blobs"].BS), three),
            $"ADD of one new and one existing member returned {Py.Repr(grown.Attributes)}");
        var members = SortedBytes((await Stored())["blobs"].BS);
        Ensure(Py.Equal(members, three), $"stored binary set after ADD is {Py.Repr(members)}");

        exc = await Refuse(Bump(2, 2));
        (code, message) = exc.CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ConditionalCheckFailedException", Refused)),
            $"the stale count size(blobs) = 2 after ADD gave {Py.Repr((code, message))}");
        Ensure(
            Py.Equal(exc.OldItem()?.GetValueOrDefault("hits"), N("1")),
            $"the stale-count refusal's prior item was {Py.Repr(exc.OldItem())}");
        Ensure(Py.Equal((await Stored())["hits"], N("1")), "a stale-count refusal still wrote hits");

        done = await Bump(3, 2)();
        Ensure(
            Py.Equal(done.Attributes, Item(("hits", N("2")))),
            $"size(blobs) = 3 after ADD returned {Py.Repr(done.Attributes)}");
        var final = await Stored();
        Ensure(
            Py.Equal(final["hits"], N("2")) && final["blobs"].BS.Count == 3,
            $"final item is {Py.Repr(final)}, expected hits 2 and three binary members");
    }
}
