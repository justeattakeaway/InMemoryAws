// Translated from behavioral/dynamodb/check_update_item_condition_between_orders_binary_as_unsigned_bytes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-between-orders-binary-as-unsigned-bytes</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionBetweenOrdersBinaryAsUnsignedBytes
{
    private const string Check = "update-item-condition-between-orders-binary-as-unsigned-bytes";

    /// <summary>
    /// `path BETWEEN lo AND hi` on a Binary attribute compares bytes as unsigned and inclusively:
    /// 0x80 0x00 lies between 0x7f and 0x81, and at a bound equal to itself, but neither below a lower
    /// bound of 0x80 0x00 0x00 nor above an upper bound of 0x80.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/HowItWorks.NamingRulesDataTypes.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-between-orders-binary-as-unsigned-bytes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-binrange-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        var span = Math.Max(20.0, ctx.TimeLeftSeconds - 40.0);
        await ddb.UntilActive(
            table,
            span,
            status => $"table not ACTIVE within {span.ToString("F0", CultureInfo.InvariantCulture)}s (status {Py.Repr(status)})");

        var key = Item(("doc", S("digest")));
        byte[] stored = [0x80, 0x00];
        await ddb.PutItemAsync(table, Item(("doc", S("digest")), ("sig", B(stored)), ("hits", N("0"))));

        async Task<AttributeValue> Hits() => (await ddb.ConsistentItem(table, key))!["hits"];

        Task<UpdateItemResponse> Count(byte[] lo, byte[] hi) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD hits :one",
            ConditionExpression = "sig BETWEEN :lo AND :hi",
            ExpressionAttributeValues = Item((":one", N("1")), (":lo", B(lo)), (":hi", B(hi))),
        });

        async Task<(string? Code, string? Message)> Failure(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"BETWEEN admitted a binary value outside its bounds: {answer}")).CodeAndMessage();

        // A leading 0x80 byte ranks above 0x7f only when bytes compare unsigned.
        await Count([0x7f], [0x81]);
        var hits = await Hits();
        Ensure(Py.Equal(hits, N("1")), $"0x8000 BETWEEN 0x7f AND 0x81 did not admit the update: {Py.Repr(hits)}");

        // Both bounds are inclusive.
        await Count(stored, stored);
        hits = await Hits();
        Ensure(Py.Equal(hits, N("2")), $"BETWEEN with both bounds equal to the value gave hits {Py.Repr(hits)}");

        // Neighbour: a longer value sharing the stored prefix is greater, so the stored value is below lo.
        var got = await Failure(() => Count([0x80, 0x00, 0x00], [0xff]));
        Ensure(Py.Equal(got, ConditionFailed), $"BETWEEN with a lower bound above the value answered {Py.Repr(got)}");
        hits = await Hits();
        Ensure(Py.Equal(hits, N("2")), $"a refused BETWEEN still changed hits to {Py.Repr(hits)}");

        // Upper bound: 0x80 is a proper prefix of the stored value, so the value lies above hi.
        got = await Failure(() => Count([0x7f], [0x80]));
        Ensure(Py.Equal(got, ConditionFailed), $"BETWEEN with an upper bound below the value answered {Py.Repr(got)}");
        hits = await Hits();
        Ensure(Py.Equal(hits, N("2")), $"an upper-bound refusal changed hits to {Py.Repr(hits)}");
    }
}
