// Translated from behavioral/dynamodb/check_update_item_condition_contains_on_binary_attribute_matches_contiguous_bytes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-on-binary-attribute-matches-contiguous-bytes</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsOnBinaryAttributeMatchesContiguousBytes
{
    private const string Check = "update-item-condition-contains-on-binary-attribute-matches-contiguous-bytes";

    private static readonly byte[] Blob = [0x00, 0x10, 0x20, 0x30, 0x40, 0xFF];

    /// <summary>
    /// UpdateItem accepts contains() on a scalar Binary attribute and holds for a contiguous byte run
    /// or the whole value; bytes only out of sequence, or an absent attribute, fail the condition.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_Condition.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-on-binary-attribute-matches-contiguous-bytes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-bincontains-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("doc", S("frame-1")));
        await ddb.PutItemAsync(table, Item(("doc", S("frame-1")), ("payload", B(Blob)), ("hits", N("0"))));

        Task<UpdateItemResponse> Mark(byte[] needle, string path = "payload") => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD hits :one",
            ConditionExpression = "contains(#p, :needle)",
            ExpressionAttributeNames = Names(("#p", path)),
            ExpressionAttributeValues = Item((":one", N("1")), (":needle", B(needle))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        async Task<string> Hits()
        {
            var item = (await ddb.ConsistentItem(table, key))!;
            Ensure(Py.Equal(item["payload"], B(Blob)), $"the Binary payload changed to {Py.Repr(item["payload"])}");
            return item["hits"].N;
        }

        var inner = await Mark([0x20, 0x30]);
        Ensure(
            Py.Equal(inner.Attributes, Item(("hits", N("1")))),
            $"contains() with an inner byte run returned {Py.Repr(inner.Attributes)}");
        var whole = await Mark(Blob);
        Ensure(
            Py.Equal(whole.Attributes, Item(("hits", N("2")))),
            $"contains() with the whole value returned {Py.Repr(whole.Attributes)}");

        (string Label, byte[] Needle, string Path)[] cases =
        [
            ("non-adjacent bytes", [0x10, 0x30], "payload"),
            ("reversed bytes", [0x30, 0x20], "payload"),
            ("an absent attribute", [0x20, 0x30], "thumbnail"),
        ];
        foreach (var (label, needle, path) in cases)
        {
            var got = (await Refusal(
                () => Mark(needle, path),
                answer => $"contains() unexpectedly held and the update ran: {answer}")).CodeAndMessage();
            Ensure(Py.Equal(got, ConditionFailed), $"contains() with {label} answered {Py.Repr(got)}");
            var count = await Hits();
            Ensure(count == "2", $"contains() with {label} failed yet the counter reads {Py.Repr(count)}");
        }
    }
}
