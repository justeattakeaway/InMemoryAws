// Translated from behavioral/dynamodb/check_update_item_add_binary_scalar_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-add-binary-scalar-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAddBinaryScalarValueRejected
{
    private const string Check = "update-item-add-binary-scalar-value-rejected";

    private static readonly (string Code, string Message) AddBinary = (
        "ValidationException",
        "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for operator " +
        "or function; operator: ADD, operand type: Binary, typeSet: ALLOWED_FOR_ADD_OPERAND");

    /// <summary>
    /// ADD with a Binary (B) value is refused as an operand of the wrong type, onto a stored B
    /// attribute and onto an absent one, and writes nothing; a Binary Set value is merged instead.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-add-binary-scalar-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-addb-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: Math.Max(10, (int)((ctx.TimeLeftSeconds - 120) / 2)));

        var key = Item(("pk", S("blob-row")));
        var seed = Item(("pk", S("blob-row")), ("digest", B([0xa1, 0xb2])), ("parts", BS([0x01])));
        await ddb.PutItemAsync(table, seed);

        Func<Task<UpdateItemResponse>> Add(string expr, Dictionary<string, AttributeValue> values) => () => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = expr,
            ExpressionAttributeValues = values,
            ReturnValues = ReturnValue.ALL_NEW,
        });

        static string Accepted(string answer) => $"the update was expected to be refused but returned {answer}";

        var got = await RefusedWith(Add("ADD digest :blob", Item((":blob", B([0xc3])))), Accepted);
        Ensure(Py.Equal(got, AddBinary), $"ADD of a B value onto a stored B attribute answered {Py.Repr(got)}");
        got = await RefusedWith(Add("ADD fresh :blob", Item((":blob", B([0xc3])))), Accepted);
        Ensure(Py.Equal(got, AddBinary), $"ADD of a B value onto an absent attribute answered {Py.Repr(got)}");
        got = await RefusedWith(Add("ADD parts :blob", Item((":blob", B([0x02])))), Accepted);
        Ensure(Py.Equal(got, AddBinary), $"ADD of a B value onto a stored Binary Set answered {Py.Repr(got)}");

        var held = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(held, seed), $"the refused ADD updates changed the item to {Py.Repr(held)}");

        // The legal neighbour: the same bytes wrapped in a Binary Set are merged or create the set.
        var merged = (await Add("ADD parts :blobs, fresh :blobs", Item((":blobs", BS([0x02]))))()).Attributes;
        Ensure(
            Py.Equal(SortedBlobs(merged["parts"]), new[] { new byte[] { 0x01 }, [0x02] }),
            $"ADD of a BS value onto a stored BS returned parts={Py.Repr(merged.GetValueOrDefault("parts"))}");
        Ensure(
            Py.Equal(SortedBlobs(merged["fresh"]), new[] { new byte[] { 0x02 } }),
            $"ADD of a BS value onto an absent attribute returned fresh={Py.Repr(merged.GetValueOrDefault("fresh"))}");

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(Sorted(final.Keys), new[] { "digest", "fresh", "parts", "pk" }), $"final item has {Py.Repr(Sorted(final.Keys))}");
        Ensure(Py.Equal(final["digest"], B([0xa1, 0xb2])), $"the B attribute changed to {Py.Repr(final["digest"])}");
        Ensure(Py.Equal(SortedBlobs(final["parts"]), new[] { new byte[] { 0x01 }, [0x02] }), $"parts read back {Py.Repr(final["parts"])}");
        Ensure(Py.Equal(SortedBlobs(final["fresh"]), new[] { new byte[] { 0x02 } }), $"fresh read back {Py.Repr(final["fresh"])}");
    }

    private static List<byte[]> SortedBlobs(AttributeValue attr)
    {
        Ensure(Py.Boto(attr).Keys.SequenceEqual(["BS"]), $"expected a binary set, got {Py.Repr(attr)}");
        return SortedBytes(attr.BS);
    }
}
