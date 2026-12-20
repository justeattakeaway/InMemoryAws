// Translated from behavioral/dynamodb/check_update_item_lsi_sort_key_over_1024_bytes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-lsi-sort-key-over-1024-bytes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemLsiSortKeyOver1024BytesRejected
{
    private const string Check = "update-item-lsi-sort-key-over-1024-bytes-rejected";

    /// <summary>
    /// A String LSI sort key, a non-key attribute of the table, is bounded at 1024 bytes: UpdateItem
    /// setting it to 1024 bytes is indexed, to 1025 bytes is refused and leaves the item and index as they were.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Constraints.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-lsi-sort-key-over-1024-bytes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-lsisk-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("doc", KeyType.HASH), new KeySchemaElement("rev", KeyType.RANGE)],
            AttributeDefinitions =
            [
                new AttributeDefinition("doc", ScalarAttributeType.S),
                new AttributeDefinition("rev", ScalarAttributeType.S),
                new AttributeDefinition("label", ScalarAttributeType.S),
            ],
            LocalSecondaryIndexes =
            [
                new LocalSecondaryIndex
                {
                    IndexName = IndexName,
                    KeySchema = [new KeySchemaElement("doc", KeyType.HASH), new KeySchemaElement("label", KeyType.RANGE)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        var key = Item(("doc", S("spec")), ("rev", S("r1")));
        await ddb.PutItemAsync(table, Item(("doc", S("spec")), ("rev", S("r1")), ("label", S("draft"))));
        var atLimit = new string('m', 1024);
        var overLimit = new string('q', 1025);

        Task<UpdateItemResponse> Relabel(string value) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET label = :l",
            ExpressionAttributeValues = Item((":l", S(value))),
        });

        await Relabel(atLimit);

        async Task<List<string>> IndexLabels() => [.. (await ddb.QueryAsync(new QueryRequest
        {
            TableName = table,
            IndexName = IndexName,
            KeyConditionExpression = "doc = :d",
            ExpressionAttributeValues = Item((":d", S("spec"))),
            ConsistentRead = true,
        })).Items.Select(i => i["label"].S)];

        var labels = await IndexLabels();
        Ensure(
            Py.Equal(labels, new[] { atLimit }),
            $"a 1024-byte LSI sort key is indexed; index labels have lengths {Py.Repr(labels.Select(x => x.Length).ToList())}");

        var got = await RefusedWith(() => Relabel(overLimit), result => $"expected a refusal, the call succeeded: {result}");
        var expected = (
            "ValidationException",
            "One or more parameter values were invalid: Size limit exceeded for Index Key label " +
            $"Actual Size: 1025 bytes Max Size: 1024 bytes IndexName: {IndexName}");
        Ensure(Py.Equal(got, expected), $"a 1025-byte LSI sort key: expected {Py.Repr(expected)}, got {Py.Repr(got)}");

        var stored = (await ddb.ConsistentItem(table, key))!["label"].S;
        Ensure(stored == atLimit, $"the refused update changed the item: label is now {stored.Length} bytes");
        labels = await IndexLabels();
        Ensure(
            Py.Equal(labels, new[] { atLimit }),
            $"the refused update changed the index: label lengths {Py.Repr(labels.Select(x => x.Length).ToList())}");
    }

    private const string IndexName = "by-label";
}
