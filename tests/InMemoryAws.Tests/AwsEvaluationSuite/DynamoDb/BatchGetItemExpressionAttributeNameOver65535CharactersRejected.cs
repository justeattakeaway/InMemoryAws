// Translated from behavioral/dynamodb/check_batch_get_item_expression_attribute_name_over_65535_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-get-item-expression-attribute-name-over-65535-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchGetItemExpressionAttributeNameOver65535CharactersRejected
{
    private const string Check = "batch-get-item-expression-attribute-name-over-65535-characters-rejected";

    /// <summary>
    /// A BatchGetItem projection placeholder resolves to a 65,535-character attribute name and
    /// returns that attribute; a 65,536-character substitute is refused with ValidationException.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-get-item-expression-attribute-name-over-65535-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-eanlen-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.UntilActive(table, 180, status => $"table never reached ACTIVE; last status {Py.Repr(status)}");

        var longest = new string('n', 65535);
        await ddb.PutItemAsync(table, Item(("id", S("row-1")), (longest, S("deep")), ("other", S("kept-out"))));

        BatchGetItemRequest Read(string name) => new()
        {
            RequestItems = new()
            {
                [table] = new KeysAndAttributes
                {
                    Keys = [Item(("id", S("row-1")))],
                    ProjectionExpression = "#wide",
                    ExpressionAttributeNames = Names(("#wide", name)),
                    ConsistentRead = true,
                },
            },
        };

        var answer = await ddb.BatchGetItemAsync(Read(longest));
        var rows = answer.Responses[table];
        Ensure(answer.UnprocessedKeys is not { Count: > 0 }, $"one consistent key came back unprocessed: {Py.Repr(answer.UnprocessedKeys)}");
        Ensure(rows.Count == 1, $"expected the one stored item, got {rows.Count} item(s)");
        var shape = rows[0].ToDictionary(kv => kv.Key.Length < 100 ? kv.Key : $"<{kv.Key.Length} chars>", kv => kv.Value, StringComparer.Ordinal);
        Ensure(
            Py.Equal(rows[0], Item((longest, S("deep")))),
            $"projection through the 65,535-character name returned {Py.Repr(shape)}, " +
            "expected only that attribute with value 'deep'");

        var tooLong = new string('n', 65536);
        var got = (await Refusal(
            () => ddb.BatchGetItemAsync(Read(tooLong)),
            accepted => $"the request was expected to be refused but was accepted: {accepted}")).CodeAndMessage();
        var expected = ("ValidationException", "Attribute name is too large, must be less than 65536 bytes for key #wide");
        var message = got.Message ?? "";
        Ensure(
            got == expected,
            $"65,536-character name: expected {Py.Repr(expected)}, got {Py.Repr(got.Code)} with message head " +
            $"{Py.Repr(message[..Math.Min(200, message.Length)])} ({message.Length} chars)");
    }
}
