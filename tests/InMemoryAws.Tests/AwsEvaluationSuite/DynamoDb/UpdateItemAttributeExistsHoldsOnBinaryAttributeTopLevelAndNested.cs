// Translated from behavioral/dynamodb/check_update_item_attribute_exists_holds_on_binary_attribute_top_level_and_nested.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-exists-holds-on-binary-attribute-top-level-and-nested</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeExistsHoldsOnBinaryAttributeTopLevelAndNested
{
    private const string Check = "update-item-attribute-exists-holds-on-binary-attribute-top-level-and-nested";

    /// <summary>
    /// attribute_exists holds on a Binary attribute at the top level and inside a map, so
    /// UpdateItem writes; a missing sibling map key fails the condition and nothing changes.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-exists-holds-on-binary-attribute-top-level-and-nested")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-aeb-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("doc", S("scan-0042")));
        byte[] digest = [.. Enumerable.Range(0, 16).Select(i => (byte)(i * 17))];
        byte[] thumb = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x00, 0xff];
        await ddb.PutItemAsync(table, Item(
            ("doc", S("scan-0042")),
            ("digest", B(digest)),
            ("media", M(("thumb", B(thumb)), ("pages", N("3")))),
            ("rev", N("1"))));

        Task<UpdateItemResponse> Revise(string condition) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD rev :one",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var top = await Revise("attribute_exists(digest)");
        Ensure(
            Py.Equal(top.Attributes, Item(("rev", N("2")))),
            $"attribute_exists on a top-level Binary returned {Py.Repr(top.Attributes)}");
        var nested = await Revise("attribute_exists(media.thumb)");
        Ensure(
            Py.Equal(nested.Attributes, Item(("rev", N("3")))),
            $"attribute_exists on a Binary inside a map returned {Py.Repr(nested.Attributes)}");
        var refused = (await Refusal(
            () => Revise("attribute_exists(media.cover)"),
            answer => $"the update should have been refused but returned {answer}")).CodeAndMessage();
        Ensure(Py.Equal(refused, ConditionFailed), $"attribute_exists on an absent map key gave {Py.Repr(refused)}");

        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(item["rev"], N("3")), $"rev is {Py.Repr(item["rev"])}, expected 3 after two writes");
        Ensure(Py.Equal(item["digest"], B(digest)), $"the Binary read back as {Py.Repr(item["digest"])}");
        Ensure(Py.Equal(item["media"].M["thumb"], B(thumb)), $"the nested Binary read back as {Py.Repr(item["media"])}");
        Ensure(!item["media"].M.ContainsKey("cover"), $"a refused condition added a key: {Py.Repr(item)}");
    }
}
