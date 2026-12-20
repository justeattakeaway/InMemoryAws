// Translated from behavioral/dynamodb/check_update_item_condition_attribute_not_exists_on_binary_value_placeholder_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-attribute-not-exists-on-binary-value-placeholder-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionAttributeNotExistsOnBinaryValuePlaceholderRejected
{
    private const string Check = "update-item-condition-attribute-not-exists-on-binary-value-placeholder-rejected";

    /// <summary>
    /// attribute_not_exists takes a document path: a Binary value placeholder is refused as invalid,
    /// while on a path holding Binary it is accepted, false while stored and true once removed.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-attribute-not-exists-on-binary-value-placeholder-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-anexb-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("doc", S("scan-0031")));
        byte[] blob = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x00, 0xfe];
        var held = Item(("doc", S("scan-0031")), ("thumb", B(blob)));
        await ddb.PutItemAsync(table, held);

        Task<UpdateItemResponse> Claim(string condition, Dictionary<string, AttributeValue> values, Dictionary<string, string>? names = null) =>
            ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET claimed_by = :who",
                ConditionExpression = condition,
                ReturnValues = ReturnValue.ALL_NEW,
                ExpressionAttributeValues = values,
                ExpressionAttributeNames = names,
            });

        Task<Dictionary<string, AttributeValue>?> Stored() => ddb.ConsistentItem(table, key);

        static string Accepted(string answer) => $"the update was expected to be refused but returned {answer}";
        var needsPath = (
            "ValidationException",
            "1 validation error detected: Invalid ConditionExpression: Operator or function requires a " +
            "document path; operator or function: attribute_not_exists");

        var literal = await RefusedWith(
            () => Claim("attribute_not_exists(:raw)", Item((":raw", B(blob)), (":who", S("worker-a")))),
            Accepted);
        Ensure(Py.Equal(literal, needsPath), $"attribute_not_exists on a Binary value answered {Py.Repr(literal)}");
        var item = await Stored();
        Ensure(Py.Equal(item, held), $"the refused update left the item as {Py.Repr(item)}, expected {Py.Repr(held)}");

        var onPath = await RefusedWith(
            () => Claim("attribute_not_exists(#t)", Item((":who", S("worker-a"))), Names(("#t", "thumb"))),
            Accepted);
        Ensure(Py.Equal(onPath, ConditionFailed), $"attribute_not_exists on the stored Binary path answered {Py.Repr(onPath)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = "REMOVE thumb" });
        var applied = await Claim("attribute_not_exists(#t)", Item((":who", S("worker-a"))), Names(("#t", "thumb")));
        var claimed = Item(("doc", S("scan-0031")), ("claimed_by", S("worker-a")));
        Ensure(
            Py.Equal(applied.Attributes, claimed),
            $"with the Binary removed the path form returned {Py.Repr(applied.Attributes)}");
        var final = await Stored();
        Ensure(Py.Equal(final, claimed), $"the item finally read back as {Py.Repr(final)}");
    }
}
