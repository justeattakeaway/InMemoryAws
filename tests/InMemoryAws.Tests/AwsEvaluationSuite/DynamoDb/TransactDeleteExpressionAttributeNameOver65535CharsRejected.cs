// Translated from behavioral/dynamodb/check_transact_delete_expression_attribute_name_over_65535_chars_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-delete-expression-attribute-name-over-65535-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactDeleteExpressionAttributeNameOver65535CharsRejected
{
    private const string Check = "transact-delete-expression-attribute-name-over-65535-chars-rejected";
    private const int Limit = 65535;

    /// <summary>
    /// A transactional Delete accepts an expression attribute name of 65535 characters and
    /// refuses one of 65536 with a validation error, leaving its item in place.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-delete-expression-attribute-name-over-65535-chars-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txdn-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTablePolling(ddb, table));
        await ddb.UntilActive(table, 180, _ => "table not ACTIVE after 180s");

        var atLimit = Item(("doc", S("draft-a")));
        var overLimit = Item(("doc", S("draft-b")));
        foreach (var key in new[] { atLimit, overLimit })
        {
            await ddb.PutItemAsync(table, new Dictionary<string, AttributeValue>(key, StringComparer.Ordinal) { ["pages"] = N("2") });
        }

        await GuardedDelete(ddb, table, atLimit, new string('q', Limit));
        Ensure(!await Present(ddb, table, atLimit), "the Delete with a 65535-character name should have removed its item");

        var got = (await Refusal(
            () => GuardedDelete(ddb, table, overLimit, new string('q', Limit + 1)),
            outcome => $"the request was accepted but should have been refused: {outcome}")).CodeAndMessage();
        var expected = ("ValidationException", "Attribute name is too large, must be less than 65536 bytes for key #gate");
        Ensure(got == expected, $"expected {Py.Repr(expected)}, got {Py.Repr(got)}");
        Ensure(await Present(ddb, table, overLimit), "a refused Delete must leave its item in place");

        // Legal neighbour on the same item: a short name lets the identical Delete through.
        await GuardedDelete(ddb, table, overLimit, "q");
        Ensure(!await Present(ddb, table, overLimit), "the Delete with a one-character name should have removed its item");
    }

    /// <summary>The check's <c>_guarded_delete</c>: a transactional Delete that runs only while the item lacks attribute <paramref name="name"/>.</summary>
    private static Task<TransactWriteItemsResponse> GuardedDelete(IAmazonDynamoDB ddb, string table, Dictionary<string, AttributeValue> key, string name) =>
        ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem
                {
                    Delete = new Delete
                    {
                        TableName = table,
                        Key = key,
                        ConditionExpression = "attribute_not_exists(#gate)",
                        ExpressionAttributeNames = Names(("#gate", name)),
                    },
                },
            ],
        });

    private static async Task<bool> Present(IAmazonDynamoDB ddb, string table, Dictionary<string, AttributeValue> key) =>
        await ddb.ConsistentItem(table, key) is not null;
}
