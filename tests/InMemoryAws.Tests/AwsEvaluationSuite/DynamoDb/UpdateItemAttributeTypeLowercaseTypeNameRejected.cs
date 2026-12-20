// Translated from behavioral/dynamodb/check_update_item_attribute_type_lowercase_type_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-type-lowercase-type-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeTypeLowercaseTypeNameRejected
{
    private const string Check = "update-item-attribute-type-lowercase-type-name-rejected";

    /// <summary>
    /// attribute_type type names are case-sensitive: "s" is not a type and the update is refused with
    /// a ValidationException, item unchanged, while "S" on the same String attribute applies it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-type-lowercase-type-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-atcase-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("profile-9")));
        await ddb.PutItemAsync(table, Item(("pk", S("profile-9")), ("nick", S("otter")), ("seen", N("0"))));

        Task<UpdateItemResponse> Tick(string typeName) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #s = #s + :step",
            ConditionExpression = "attribute_type(#n, :t)",
            ExpressionAttributeNames = Names(("#s", "seen"), ("#n", "nick")),
            ExpressionAttributeValues = Item((":step", N("1")), (":t", S(typeName))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        async Task<string> Seen() => (await ddb.ConsistentItem(table, key))!["seen"].N;

        var got = await RefusedWith(() => Tick("s"), answer => $"the call was expected to be refused but returned {answer}");
        Ensure(
            Py.Equal(got, (
                "ValidationException",
                "1 validation error detected: Invalid ConditionExpression: Invalid attribute type name " +
                "found; type: s, valid types: {S,SS,N,NS,B,BS,BOOL,NULL,L,M}")),
            $"attribute_type with the type name 's' answered {Py.Repr(got)}");
        var seen = await Seen();
        Ensure(seen == "0", $"the refused update left seen at {Py.Repr(seen)}, expected '0'");

        var applied = await Tick("S");
        Ensure(
            Py.Equal(applied.Attributes, Item(("seen", N("1")))),
            $"attribute_type(nick, 'S') on a String attribute returned {Py.Repr(applied.Attributes)}");
        seen = await Seen();
        Ensure(seen == "1", $"after the accepted update seen reads {Py.Repr(seen)}, expected '1'");
    }
}
