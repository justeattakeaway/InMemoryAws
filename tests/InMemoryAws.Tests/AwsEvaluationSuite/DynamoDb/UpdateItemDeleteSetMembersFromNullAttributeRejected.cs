// Translated from behavioral/dynamodb/check_update_item_delete_set_members_from_null_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-delete-set-members-from-null-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemDeleteSetMembersFromNullAttributeRejected
{
    private const string Check = "update-item-delete-set-members-from-null-attribute-rejected";

    /// <summary>
    /// DELETE of String Set members from an attribute holding NULL is refused as a type error
    /// and the NULL stays, while the same DELETE operand against a String Set removes its member.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-delete-set-members-from-null-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-null-del-");
        await ddb.CreateKeyedTable(table, "owner", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 25));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("owner", S("kim")));
        await ddb.PutItemAsync(table, Item(("owner", S("kim")), ("badges", Null()), ("rolenames", SS("admin", "viewer"))));
        var operand = Item((":gone", SS("admin")));

        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "DELETE badges :gone",
                ExpressionAttributeValues = operand,
            }),
            resp => $"DELETE succeeded where a refusal was expected: {resp}")).CodeAndMessage();
        (string, string) wrongType = ("ValidationException", IncorrectOperandType);
        Ensure(
            Py.Equal(got, wrongType),
            $"DELETE badges :gone with badges NULL answered {Py.Repr(got)}, expected " +
            $"{Py.Repr(wrongType)}");
        var same = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(same["badges"], Null()), $"the refused DELETE left badges {Py.Repr(same["badges"])}");
        Ensure(
            Py.Equal(Sorted(same["rolenames"].SS), new[] { "admin", "viewer" }),
            $"the refused DELETE changed rolenames to {Py.Repr(same["rolenames"])}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE rolenames :gone",
            ExpressionAttributeValues = operand,
        });
        var trimmed = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(trimmed["rolenames"], SS("viewer")),
            $"DELETE rolenames :gone on a String Set left {Py.Repr(trimmed["rolenames"])}");
        Ensure(Py.Equal(trimmed["badges"], Null()), $"badges became {Py.Repr(trimmed["badges"])}");
    }
}
