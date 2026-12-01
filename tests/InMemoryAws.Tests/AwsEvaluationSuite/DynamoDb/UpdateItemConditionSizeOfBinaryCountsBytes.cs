// Translated from behavioral/dynamodb/check_update_item_condition_size_of_binary_counts_bytes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-size-of-binary-counts-bytes</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionSizeOfBinaryCountsBytes
{
    private const string Check = "update-item-condition-size-of-binary-counts-bytes";

    // Seven raw bytes that are not valid UTF-8; their base64 text is twelve characters long.
    private static readonly byte[] Blob = [0x00, 0xff, 0xfe, 0x80, 0x01, 0x02, 0x03];

    /// <summary>
    /// In a condition, size() of a Binary attribute is its raw byte count, so a write guarded by
    /// that count goes through and one guarded by the base64 text length is refused, item untouched.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-size-of-binary-counts-bytes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-sizebin-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => DropTableWhenSettled(ddb, table));
        var allowed = Math.Max(20.0, Math.Min(240.0, ctx.TimeLeftSeconds - 45.0));
        await ddb.UntilActive(table, allowed, status => $"table stayed {Py.Repr(status)} for {allowed:F0}s, never ACTIVE");

        var key = Item(("pk", S("blob-holder")));
        await ddb.PutItemAsync(table, Item(("pk", S("blob-holder")), ("payload", B(Blob)), ("hits", N("0"))));
        var byteCount = Blob.Length;
        var textLength = Convert.ToBase64String(Blob).Length;
        Ensure(byteCount != textLength, "the fixture must tell bytes from base64 characters apart");

        var accepted = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = hits + :one",
            ConditionExpression = "size(payload) = :n",
            ExpressionAttributeValues = Item((":one", N("1")), (":n", N(byteCount.ToString(CultureInfo.InvariantCulture)))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(accepted.Attributes, Item(("hits", N("1")))),
            $"size(payload) = {byteCount} on a {byteCount}-byte Binary should let the write through; " +
            $"UPDATED_NEW was {Py.Repr(accepted.Attributes)}");

        var ranged = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = hits + :one",
            ConditionExpression = "size(payload) BETWEEN :lo AND :hi",
            ExpressionAttributeValues = Item(
                (":one", N("1")),
                (":lo", N(byteCount.ToString(CultureInfo.InvariantCulture))),
                (":hi", N((textLength - 1).ToString(CultureInfo.InvariantCulture)))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(ranged.Attributes, Item(("hits", N("2")))),
            $"size(payload) BETWEEN {byteCount} AND {textLength - 1} should hold; " +
            $"UPDATED_NEW was {Py.Repr(ranged.Attributes)}");

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET hits = hits + :one",
                ConditionExpression = "size(payload) = :n",
                ExpressionAttributeValues = Item((":one", N("1")), (":n", N(textLength.ToString(CultureInfo.InvariantCulture)))),
            }),
            answer => $"the call was expected to fail but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message ?? ""), ConditionFailed),
            $"size(payload) = {textLength} (the base64 length) should fail the condition; " +
            $"got {Py.Repr(code)} {Py.Repr(message ?? "")}");

        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(stored["hits"], N("2")),
            $"only the two writes whose size() condition held may land; hits is {Py.Repr(stored["hits"])}");
        Ensure(
            Py.Equal(stored["payload"], B(Blob)),
            $"the Binary attribute must read back byte for byte; got {Py.Repr(stored["payload"])}");
    }

    /// <summary>The check's <c>_drop_table</c>: a table still settling answers ResourceInUseException, so back off.</summary>
    private static async Task DropTableWhenSettled(IAmazonDynamoDB ddb, string table)
    {
        var pause = 1.0;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => ddb.DeleteTableAsync(table));
            if (error is null || error.Code == "ResourceNotFoundException")
            {
                return;
            }

            if (error.Code != "ResourceInUseException" || attempt == 7)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 8.0);
        }
    }
}
