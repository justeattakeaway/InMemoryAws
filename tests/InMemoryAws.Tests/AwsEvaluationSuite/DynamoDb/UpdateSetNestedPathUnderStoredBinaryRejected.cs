// Translated from behavioral/dynamodb/check_update_set_nested_path_under_stored_binary_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-set-nested-path-under-stored-binary-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateSetNestedPathUnderStoredBinaryRejected
{
    private const string Check = "update-set-nested-path-under-stored-binary-rejected";

    private const string InvalidPath = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// SET through a dotted path whose parent is stored as binary is refused as an invalid
    /// document path and leaves the item unchanged; the same path under a stored map is set.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-set-nested-path-under-stored-binary-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var tableName = FidelityContext.UniqueName("sim2real-binpath-");
        await ddb.CreateKeyedTable(tableName, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, tableName, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(tableName, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("doc", S("scan-0031")));
        byte[] payload = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x00, 0x10];
        await ddb.PutItemAsync(tableName, Item(
            ("doc", S("scan-0031")),
            ("thumb_img", B(payload)),
            ("doc_meta", M(("pages", N("2"))))));
        var expected = ("ValidationException", InvalidPath);

        var literal = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = tableName,
                Key = key,
                UpdateExpression = "SET thumb_img.pic_kind = :fmt",
                ExpressionAttributeValues = Item((":fmt", S("png"))),
            }),
            answer => $"update unexpectedly succeeded: {answer}")).CodeAndMessage();
        Ensure(Py.Equal(literal, expected), $"SET thumb_img.pic_kind on binary answered {Py.Repr(literal)}");

        var named = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = tableName,
                Key = key,
                UpdateExpression = "SET #t.#f = :fmt, seen_at = :fmt",
                ExpressionAttributeNames = Names(("#t", "thumb_img"), ("#f", "pic_kind")),
                ExpressionAttributeValues = Item((":fmt", S("png"))),
            }),
            answer => $"update unexpectedly succeeded: {answer}")).CodeAndMessage();
        Ensure(Py.Equal(named, expected), $"SET #t.#f on binary answered {Py.Repr(named)}");

        var before = await ddb.ConsistentItem(tableName, key);
        var stored = Item(("doc", S("scan-0031")), ("thumb_img", B(payload)), ("doc_meta", M(("pages", N("2")))));
        Ensure(Py.Equal(before, stored), $"the refused updates changed the item to {Py.Repr(before)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tableName,
            Key = key,
            UpdateExpression = "SET doc_meta.pic_kind = :fmt",
            ExpressionAttributeValues = Item((":fmt", S("png"))),
        });
        var after = (await ddb.ConsistentItem(tableName, key))!;
        Ensure(
            Py.Equal(after["doc_meta"], M(("pages", N("2")), ("pic_kind", S("png")))),
            $"SET doc_meta.pic_kind under a map gave {Py.Repr(after["doc_meta"])}");
        Ensure(Py.Equal(after["thumb_img"], B(payload)), $"the binary became {Py.Repr(after["thumb_img"])}");
    }
}
