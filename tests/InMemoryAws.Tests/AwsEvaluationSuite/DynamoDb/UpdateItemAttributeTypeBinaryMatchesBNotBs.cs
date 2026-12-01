// Translated from behavioral/dynamodb/check_update_item_attribute_type_binary_matches_b_not_bs.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-type-binary-matches-b-not-bs</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeTypeBinaryMatchesBNotBs
{
    private const string Check = "update-item-attribute-type-binary-matches-b-not-bs";

    /// <summary>
    /// attribute_type(path, 'B') holds on a Binary attribute and the UpdateItem applies; 'BS'
    /// on that Binary and 'B' on a Binary Set fail the condition, and a lowercase 'b' is invalid.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-type-binary-matches-b-not-bs")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-atb-");
        await ddb.CreateKeyedTable(table, "part", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("part", S("gear-12")));
        byte[] blob = [0x00, 0x01, 0xfe, 0xff];
        await ddb.PutItemAsync(table, Item(
            ("part", S("gear-12")),
            ("blob", B(blob)),
            ("chunks", BS([0x0a], [0x0b])),
            ("marks", L())));

        Task<UpdateItemResponse> Mark(string path, string typeName) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET marks = list_append(marks, :m)",
            ConditionExpression = "attribute_type(#p, :t)",
            ExpressionAttributeNames = Names(("#p", path)),
            ExpressionAttributeValues = Item((":t", S(typeName)), (":m", L(S($"{path}:{typeName}")))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        async Task<(string? Code, string? Message)> RefusedWith(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"the call was expected to fail but returned {answer}")).CodeAndMessage();

        var held = await Mark("blob", "B");
        Ensure(
            Py.Equal(held.Attributes, Item(("marks", L(S("blob:B"))))),
            $"attribute_type(blob, 'B') on a Binary returned {Py.Repr(held.Attributes)}");
        var asSet = await RefusedWith(() => Mark("blob", "BS"));
        Ensure(Py.Equal(asSet, ConditionFailed), $"attribute_type(blob, 'BS') on a Binary gave {Py.Repr(asSet)}");
        var onSet = await RefusedWith(() => Mark("chunks", "B"));
        Ensure(Py.Equal(onSet, ConditionFailed), $"attribute_type(chunks, 'B') on a Binary Set gave {Py.Repr(onSet)}");
        var lowercase = await RefusedWith(() => Mark("blob", "b"));
        Ensure(
            Py.Equal(lowercase, (
                "ValidationException",
                "1 validation error detected: Invalid ConditionExpression: Invalid attribute type name " +
                "found; type: b, valid types: {S,SS,N,NS,B,BS,BOOL,NULL,L,M}")),
            $"attribute_type with the type name 'b' gave {Py.Repr(lowercase)}");

        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(item["marks"], L(S("blob:B"))),
            $"marks is {Py.Repr(item["marks"])}; only the 'B' condition should have written");
        Ensure(Py.Equal(item["blob"], B(blob)), $"the Binary read back as {Py.Repr(item["blob"])}");
        Ensure(
            Py.Equal(SortedBytes(item["chunks"].BS), new byte[][] { [0x0a], [0x0b] }),
            $"the Binary Set read back as {Py.Repr(item["chunks"])}");
    }
}
