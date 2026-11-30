// Translated from behavioral/dynamodb/check_transact_get_items_attribute_name_value_length_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-get-items-attribute-name-value-length-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactGetItemsAttributeNameValueLengthBoundsRejected
{
    private const string Check = "transact-get-items-attribute-name-value-length-bounds-rejected";
    private const double TableGoneWaitS = 120.0;
    private const int NameMax = 65535;

    /// <summary>
    /// A TransactGetItems projection placeholder may stand for an attribute name of up to 65535
    /// characters and returns that attribute; one character longer is refused, and so is an empty name.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ServiceQuotas.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-get-items-attribute-name-value-length-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-tgnlen-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: (int)(TableGoneWaitS / 2)));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var longest = new string('n', NameMax - 1) + "z";
        var key = Item(("sku", S("widget-9")));
        await ddb.PutItemAsync(table, Item(("sku", S("widget-9")), (longest, S("far-end")), ("colour", S("teal"))));

        var atLimit = (await ProjectedGet(ddb, table, key, longest)).Responses;
        Ensure(atLimit.Count == 1, $"expected one response for one Get, got {atLimit.Count}");
        var item = atLimit[0].Item;
        Ensure(item is not null, "the Get at the 65535-character name returned no item");
        Ensure(
            item.Keys.SequenceEqual([longest]) && Py.Equal(item[longest], S("far-end")),
            $"projecting the 65535-character name returned attributes of lengths " +
            $"{Py.Repr(item.Keys.Select(k => k.Length).Order().ToList())} with values {Py.Repr(Sorted(item.Values.Select(Py.Repr)))}, " +
            "expected only that attribute with S 'far-end'");

        static string Accepted(string answer) => $"the call was expected to be refused but returned {answer[..Math.Min(200, answer.Length)]}";
        var over = longest + "z";
        var (code, message) = (await Refusal(() => ProjectedGet(ddb, table, key, over), Accepted)).CodeAndMessage();
        var expectedOver = $"Attribute name is too large, must be less than {NameMax + 1} bytes for key #col";
        Ensure(
            (code, message) == ("ValidationException", expectedOver),
            $"a 65536-character name gave {Py.Repr((code, (message ?? "")[..Math.Min(400, (message ?? "").Length)]))}, expected " +
            $"{Py.Repr(("ValidationException", expectedOver))}");

        (code, message) = (await Refusal(() => ProjectedGet(ddb, table, key, ""), Accepted)).CodeAndMessage();
        var expectedEmpty = "ExpressionAttributeNames contains invalid value: Empty attribute name for key #col";
        Ensure(
            (code, message) == ("ValidationException", expectedEmpty),
            $"an empty attribute name gave {Py.Repr((code, message))}, expected {Py.Repr(("ValidationException", expectedEmpty))}");

        var neighbour = (await ProjectedGet(ddb, table, key, "colour")).Responses[0].Item;
        Ensure(
            Py.Equal(neighbour, Item(("colour", S("teal")))),
            $"projecting a short name through the same placeholder returned {Py.Repr(neighbour)}");
    }

    /// <summary>The check's <c>_projected_get</c>: TransactGetItems of one Get that projects the attribute <paramref name="name"/> through <c>#col</c>.</summary>
    private static Task<TransactGetItemsResponse> ProjectedGet(IAmazonDynamoDB ddb, string table, Dictionary<string, AttributeValue> key, string name) =>
        ddb.TransactGetItemsAsync(new TransactGetItemsRequest
        {
            TransactItems =
            [
                new TransactGetItem
                {
                    Get = new Get
                    {
                        TableName = table,
                        Key = key,
                        ProjectionExpression = "#col",
                        ExpressionAttributeNames = Names(("#col", name)),
                    },
                },
            ],
        });
}
