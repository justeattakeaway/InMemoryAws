// Translated from behavioral/dynamodb/check_update_list_append_on_binary_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-list-append-on-binary-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateListAppendOnBinarySetRejected
{
    private const string Check = "update-list-append-on-binary-set-rejected";

    /// <summary>
    /// list_append over a stored Binary Set is refused as a wrong operand type and leaves the set
    /// as it was; the same append on a List applies, and ADD grows the Binary Set instead.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-list-append-on-binary-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await OpenTable(ctx, ddb);
        var key = Item(("id", S("blob-holder")));
        var original = Item(
            ("id", S("blob-holder")),
            ("digests", BS([0x01, 0x02], [0x03, 0x04])),
            ("chunks", L(B([0x01, 0x02]))));
        await ddb.PutItemAsync(table, original);
        var more = L(B([0x05, 0x06]));

        Func<Task<UpdateItemResponse>> AppendTo(string attr) => () => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #t = list_append(#t, :more)",
            ExpressionAttributeNames = Names(("#t", attr)),
            ExpressionAttributeValues = Item((":more", more)),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var (code, message) = (await Refusal(
            AppendTo("digests"),
            answer => $"expected the update to be refused, but it returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", IncorrectOperandType)),
            $"list_append(digests, :more) with digests stored as BS answered {Py.Repr(code)} ({Py.Repr(message)}), " +
            $"expected ValidationException {Py.Repr(IncorrectOperandType)}");

        var unchanged = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Blobs(unchanged, "digests"), Blobs(original, "digests")),
            $"the refused append still changed digests to {Py.Repr(unchanged["digests"])}");
        Ensure(
            Py.Equal(unchanged["chunks"], original["chunks"]),
            $"the refused append changed chunks to {Py.Repr(unchanged["chunks"])}");

        var appended = await AppendTo("chunks")();
        Ensure(
            Py.Equal(appended.Attributes, Item(("chunks", L(B([0x01, 0x02]), B([0x05, 0x06]))))),
            $"list_append(chunks, :more) on a List returned {Py.Repr(appended.Attributes)}");

        var grown = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD digests :more",
            ExpressionAttributeValues = Item((":more", BS([0x05, 0x06]))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(Blobs(grown, "digests"), new byte[][] { [0x01, 0x02], [0x03, 0x04], [0x05, 0x06] }),
            $"ADD digests :more returned {Py.Repr(grown)}, expected the Binary Set to gain one member");

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Blobs(final, "digests"), new byte[][] { [0x01, 0x02], [0x03, 0x04], [0x05, 0x06] }),
            $"a consistent read shows digests {Py.Repr(final["digests"])}");
        Ensure(
            Py.Equal(final["chunks"], L(B([0x01, 0x02]), B([0x05, 0x06]))),
            $"a consistent read shows chunks {Py.Repr(final["chunks"])}");
    }

    /// <summary>The check's <c>_open_table</c>: an on-demand table keyed by a string <c>id</c>, ACTIVE, its delete registered.</summary>
    private static async Task<string> OpenTable(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var name = FidelityContext.UniqueName("sim2real-bsappend-");
        await ddb.CreateKeyedTable(name, "id", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 60));
        await ddb.UntilActive(
            name,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0)),
            status => $"table {name} still {Py.Repr(status)} when its wait ran out");
        return name;
    }

    /// <summary>The check's <c>_blobs</c>: the Binary Set's members, sorted.</summary>
    private static List<byte[]> Blobs(Dictionary<string, AttributeValue> item, string attr) => SortedBytes(item[attr].BS);
}
