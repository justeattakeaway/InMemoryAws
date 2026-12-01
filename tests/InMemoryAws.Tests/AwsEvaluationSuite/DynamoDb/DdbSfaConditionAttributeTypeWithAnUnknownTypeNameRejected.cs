// Translated from behavioral/dynamodb/check_ddb_sfa_condition_attribute_type_with_an_unknown_type_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-condition-attribute-type-with-an-unknown-type-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaConditionAttributeTypeWithAnUnknownTypeNameRejected
{
    private const string Check = "ddb-sfa-condition-attribute-type-with-an-unknown-type-name-rejected";

    private static Dictionary<string, AttributeValue> Key() => Item(("id", S("user-001")), ("timestamp", N("1700000000")));

    private static Dictionary<string, AttributeValue> ItemWithScore(string score) =>
        Item(("id", S("user-001")), ("timestamp", N("1700000000")), (Attr, S("active")), ("score", N(score)));

    /// <summary>
    /// PutItem's ConditionExpression attribute_type(#a, :t) with :t naming no DynamoDB type is
    /// refused ValidationException, not ConditionalCheckFailedException, and the write never applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-condition-attribute-type-with-an-unknown-type-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "neg", maxAttempts: 30);
        await ddb.PutItemAsync(name, ItemWithScore("100"));

        // Positive control: the correctly typed condition (status IS a string) lets the write through.
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = name,
            Item = ItemWithScore("200"),
            ConditionExpression = "attribute_type(#a, :t)",
            ExpressionAttributeNames = Names(("#a", Attr)),
            ExpressionAttributeValues = Item((":t", S("S"))),
        });
        var afterControl = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Key(), ConsistentRead = true })).Item;
        Ensure(
            Py.Equal(afterControl.GetValueOrDefault("score"), N("200")),
            $"the correctly typed condition left score at {Py.Repr(afterControl.GetValueOrDefault("score"))}, expected 200");

        // Break exactly one thing: the type operand names no DynamoDB type.
        var (code, message) = await Error(() => ddb.PutItemAsync(new PutItemRequest
        {
            TableName = name,
            Item = ItemWithScore("999"),
            ConditionExpression = "attribute_type(#a, :t)",
            ExpressionAttributeNames = Names(("#a", Attr)),
            ExpressionAttributeValues = Item((":t", S("STRING"))),
        }));
        Ensure(
            code == "ValidationException",
            $"the malformed condition was refused with {Py.Repr(code)} ({Py.Repr(message)}), expected " +
            "ValidationException, not ConditionalCheckFailedException");
        const string expected =
            "1 validation error detected: Invalid ConditionExpression: Invalid attribute type name " +
            "found; type: STRING, valid types: {S,SS,N,NS,B,BS,BOOL,NULL,L,M}";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // The effect is absent: an independent read shows the write never applied.
        var afterReject = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Key(), ConsistentRead = true })).Item;
        Ensure(
            Py.Equal(afterReject.GetValueOrDefault("score"), N("200")),
            $"after the rejection score was {Py.Repr(afterReject.GetValueOrDefault("score"))}, expected it to stay at 200");
    }
}
